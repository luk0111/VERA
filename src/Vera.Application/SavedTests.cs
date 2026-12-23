using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vera.Application;

/// <summary>A test the tester kept without having to run it, or a draft of one.</summary>
/// <param name="Name">What the tester called it; empty for a draft.</param>
/// <param name="App">RunningAppInfo.Name of the app it is for.</param>
/// <param name="When">When it was last changed.</param>
/// <param name="What">What is in the text box, or what the steps were asked for.</param>
public sealed record SavedTest(string Name, string App, DateTimeOffset When, string What)
{
    /// <summary>What the tester wrote before VERA's question.</summary>
    public IReadOnlyList<string> Asked { get; init; } = [];

    /// <summary>The steps as written, also one that isn't a step yet.</summary>
    public IReadOnlyList<string> Steps { get; init; } = [];

    public bool LookAgain { get; init; }

    /// <summary>VERA proposed the steps and the tester hasn't changed them.</summary>
    public bool ProposedByVera { get; init; }

    [JsonConverter(typeof(SheetInFile))]
    public TaskSheet? Sheet { get; init; }

    public string? Note { get; init; }

    public IReadOnlyList<string> LeftOut { get; init; } = [];

    public IReadOnlyList<TalkLine>? Talk { get; init; }

    public bool IsDraft { get; init; }

    /// <summary><see cref="Id"/> of the saved test a draft changes.</summary>
    public string? DraftOf { get; init; }

    /// <summary>The file's name without .json; null when not in a file.</summary>
    [JsonIgnore]
    public string? Id { get; init; }

    /// <summary>The steps to run; null when there are none or VERA doesn't know one of them.</summary>
    public IReadOnlyList<StepCommand>? Commands()
    {
        try
        {
            var commands = Steps.Select(StepParser.Parse).OfType<StepCommand>().ToList();
            return commands.Count > 0 && commands.Count == Steps.Count ? commands : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>Keeps the tester's saved tests and drafts as files in one folder, one per test.</summary>
public sealed class SavedTests(string folder)
{
    /// <summary>Beside the past tests.</summary>
    public const string DefaultFolder = "runs/saved";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Writes over the file of <see cref="SavedTest.Id"/>, or a new one without it. Returns the test with its Id.</summary>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written to.</exception>
    public SavedTest Save(SavedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        Directory.CreateDirectory(folder);
        var id = test.Id;
        if (PathOf(id) is not { } path)
        {
            var name = test.When.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            id = name;
            for (var i = 2; File.Exists(path = Path.Combine(folder, id + ".json")); i++)
            {
                id = $"{name}-{i}";
            }
        }

        WholeFile.Write(path, JsonSerializer.Serialize(test, Options));
        return test with { Id = id };
    }

    /// <summary>Deletes the file for good. Nothing happens when it is gone.</summary>
    /// <exception cref="IOException">The file couldn't be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be deleted by this user.</exception>
    public void Delete(string id)
    {
        // File.Delete throws when the folder is gone too.
        if (PathOf(id) is { } path && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>Null when it is gone or can't be read.</summary>
    public SavedTest? Find(string id) => PathOf(id) is { } path ? Read(path) : null;

    /// <summary>Every saved test and draft, newest first. Files that can't be read are skipped.</summary>
    public IReadOnlyList<SavedTest> List()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(folder, "*.json").Select(Read).OfType<SavedTest>()
            .OrderByDescending(t => t.When)];
    }

    // An Id is only ever a file's name, so it can't reach outside the folder.
    private string? PathOf(string? id) =>
        !string.IsNullOrEmpty(id) && Path.GetFileName(id) == id && !id.Contains(':', StringComparison.Ordinal)
            ? Path.Combine(folder, id + ".json") : null;

    private static SavedTest? Read(string path)
    {
        try
        {
            // A file from something else can leave any of them out.
            return JsonSerializer.Deserialize<SavedTest>(File.ReadAllText(path)) is { Name: not null, App: not null, What: not null, Asked: not null, Steps: not null, LeftOut: not null } test
                && test.Asked.All(a => a is not null) && test.Steps.All(s => s is not null) && test.LeftOut.All(l => l is not null)
                && test.Talk?.All(t => t?.Text is not null) != false
                ? test with { Id = Path.GetFileNameWithoutExtension(path) } : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
