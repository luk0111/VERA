using Vera.Core;
using Vera.Replay;

namespace Vera.Application;

/// <summary>A saved run to play again without the AI (#36): its folder, its record, and the steps to play.</summary>
public sealed record ReplaySource(string Folder, RunRecord Record)
{
    /// <summary>The steps the first run reached, up to and including the one that ended it: the replay asks only whether that repeats.</summary>
    public IReadOnlyList<StepCommand> Steps { get; } =
        [.. Record.Steps.Where(s => s.Outcome is not null).Select(s => StepParser.Parse(s.Step) ?? throw new FormatException($"Step {s.Number} can't be read: {s.Step}"))];

    /// <summary>The first run's folder name, e.g. <c>20261212-101500</c>.</summary>
    public string Name => Path.GetFileName(Folder.TrimEnd(Path.DirectorySeparatorChar));

    /// <exception cref="FileNotFoundException">The folder has no record.</exception>
    /// <exception cref="System.Text.Json.JsonException">The record can't be read.</exception>
    /// <exception cref="FormatException">A step in it can't be read.</exception>
    public static ReplaySource Load(string folder) => new(folder, RunRecordFile.Load(folder));

    /// <summary>
    /// The runs of <paramref name="app"/> in <paramref name="outputDirectory"/>, newest first.
    /// Replays, runs stopped before their first step and runs that can't be read are left out.
    /// </summary>
    public static IReadOnlyList<ReplaySource> List(string outputDirectory, string app)
    {
        if (!Directory.Exists(outputDirectory))
        {
            return [];
        }

        var runs = new List<ReplaySource>();
        foreach (var folder in Directory.EnumerateDirectories(outputDirectory).Where(f => File.Exists(Path.Combine(f, RunRecordFile.Name))))
        {
            try
            {
                var run = Load(folder);
                if (run.Record.ReplayOf is null && run.Steps.Count > 0 && string.Equals(run.Record.App, app, StringComparison.Ordinal))
                {
                    runs.Add(run);
                }
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException or FormatException or UnauthorizedAccessException)
            {
                // A run that can't be read can't be replayed: it isn't offered.
            }
        }

        return [.. runs.OrderByDescending(r => r.Name, StringComparer.Ordinal)];
    }

    /// <summary>The element the record keeps, ready to be found again with <see cref="ElementFinder.Same"/>. A record without a source is the system's own element.</summary>
    internal static UiElement Element(ElementRecord e) =>
        new(0, e.Role, e.Name, new ScreenRect(e.X, e.Y, e.Width, e.Height), true, e.Locator,
            Source: Enum.TryParse<ElementSource>(e.Source, out var source) ? source : ElementSource.UiTree, Occurrence: e.Occurrence);

    /// <summary>
    /// Whether the record is a box the model drew, kept with its window's place and size: one that can be put back on a later reading without the model.
    /// Lines of text VERA read are found again by their text instead.
    /// </summary>
    internal static bool IsDrawnBox(ElementRecord e) =>
        e is { WindowWidth: not null, WindowHeight: not null, WindowX: not null, WindowY: not null } && StepRunner.IsDrawnBox(Element(e));
}
