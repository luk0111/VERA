using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vera.Application;

/// <summary>A <see cref="StepPart"/> of a past test.</summary>
/// <param name="Kind">A <see cref="StepPartKind"/>, or one another version of VERA knows.</param>
/// <param name="State">A <see cref="PartState"/>, or one another version of VERA knows.</param>
public sealed record PastPart(string Kind, string State, string Text)
{
    /// <summary><see cref="StepPart.Note"/>, for the result right after the test. Never saved: those are the model's words.</summary>
    [JsonIgnore]
    public string? Note { get; init; }
}

/// <summary>One step of a past test.</summary>
/// <param name="Text">The step as it is written, with <c>{{secret:name}}</c> and never the secret.</param>
/// <param name="Outcome">A <see cref="StepOutcome"/>; null when the step wasn't reached.</param>
/// <param name="Screenshot">The picture's path; null when there is none.</param>
/// <param name="Parts"><see cref="StepResult.Parts"/>; null when the step has none, and for a test from before this was kept.</param>
public sealed record PastStep(string Text, string? Outcome, string? Message, string? Screenshot, IReadOnlyList<PastPart>? Parts = null)
{
    /// <summary><see cref="StepResult.Detour"/>; null also for a test from before this was kept.</summary>
    public string? Detour { get; init; }

    /// <summary><see cref="TestStep.Replaced"/>; false for a test from before this was kept.</summary>
    public bool Replaced { get; init; }
}

/// <summary>One thing that was said while a test was made and ran.</summary>
/// <param name="ByVera">False for the tester.</param>
public sealed record TalkLine(bool ByVera, string Text, DateTimeOffset When);

/// <summary>A test that ran, so the tester can look at it and run it again.</summary>
/// <param name="Name">What the tester asked VERA to check.</param>
/// <param name="Verdict">A <see cref="Vera.Core.Verdict"/>.</param>
/// <param name="Problem">Why it ended early, when no step says it.</param>
/// <param name="Talk">What the tester and VERA said; null for a test from before this was kept.</param>
/// <param name="Sheet">What VERA understood of the task; null when the model didn't say, or for a test from before this was kept.</param>
/// <param name="Unfinished"><see cref="TestResult.Unfinished"/>; false for a test from before this was kept.</param>
public sealed record PastTest(
    string Name, string App, DateTimeOffset When, string Verdict, IReadOnlyList<PastStep> Steps, bool ProposedByVera, bool StoppedByTester = false, string? Problem = null,
    IReadOnlyList<TalkLine>? Talk = null, [property: JsonConverter(typeof(SheetInFile))] TaskSheet? Sheet = null, bool Unfinished = false)
{
    /// <summary>Where it is saved; null when it isn't.</summary>
    [JsonIgnore]
    public string? File { get; init; }

    /// <summary>The name the tester gave it afterwards; null when none.</summary>
    public string? Title { get; init; }

    public bool Starred { get; init; }

    /// <summary><see cref="SavedTest.Id"/> of the saved test it ran from; null when it wasn't saved.</summary>
    public string? SavedId { get; init; }

    /// <summary>What it is listed as.</summary>
    [JsonIgnore]
    public string Shown => string.IsNullOrWhiteSpace(Title) ? Name : Title;

    /// <summary>The steps to run again, without those another way took the place of; null when VERA doesn't know one of them.</summary>
    public IReadOnlyList<StepCommand>? Commands()
    {
        try
        {
            var steps = Steps.Where(s => !s.Replaced).ToList();
            var commands = steps.Select(s => StepParser.Parse(s.Text)).OfType<StepCommand>().ToList();
            return commands.Count > 0 && commands.Count == steps.Count ? commands : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

// A sheet that can't be read is left out: the test still opens.
internal sealed class SheetInFile : JsonConverter<TaskSheet>
{
    public override TaskSheet? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        try
        {
            // A file from something else can leave any of them out.
            return document.RootElement.Deserialize<TaskSheet>(options) is { Goal: not null, PassesWhen: not null, Assumed: not null } sheet
                && sheet.PassesWhen.All(c => c is { Text: not null, Checks: not null } && c.Checks.All(t => t is not null))
                && sheet.Assumed.All(a => a is not null) ? sheet : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, TaskSheet value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
}

/// <summary>Keeps the window's tests as files in one folder, one per run.</summary>
public sealed class PastTests(string folder)
{
    /// <summary>Beside the runs' own folders.</summary>
    public const string DefaultFolder = "runs/tests";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Keeps the run in a new file. Returns it with <see cref="PastTest.File"/>.</summary>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written to.</exception>
    public PastTest Save(PastTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        Directory.CreateDirectory(folder);
        var name = test.When.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, name + ".json");
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name}-{i}.json");
        }

        WholeFile.Write(path, JsonSerializer.Serialize(test, Options));
        return test with { File = path };
    }

    /// <summary>Writes a changed test over its file.</summary>
    /// <exception cref="ArgumentException">It has no <see cref="PastTest.File"/>.</exception>
    /// <exception cref="FileNotFoundException">The file is gone: a deleted test must not come back.</exception>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be written to.</exception>
    public PastTest Update(PastTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        var file = test.File ?? throw new ArgumentException("The test was never saved.", nameof(test));

        // Only ever a file in this store's folder.
        var path = Path.Combine(folder, Path.GetFileName(file));
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The test was deleted.", path);
        }

        WholeFile.Write(path, JsonSerializer.Serialize(test, Options));
        return test;
    }

    /// <summary>Deletes the test, and the pictures and the record of its run. It can't be undone.</summary>
    /// <exception cref="IOException">A file couldn't be deleted. The test is then still listed, so it can be tried again.</exception>
    /// <exception cref="UnauthorizedAccessException">A file can't be deleted by this user.</exception>
    public void Delete(PastTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        foreach (var run in test.Steps.Select(s => RunFolder(s.Screenshot)).OfType<string>().Distinct().Where(Directory.Exists))
        {
            // Only what VERA writes there: anything else in the folder isn't VERA's to delete.
            foreach (var file in Directory.EnumerateFiles(run).Where(f => IsPicture(Path.GetFileName(f)) || Path.GetFileName(f) == "run.json").ToList())
            {
                File.Delete(file);
            }

            if (!Directory.EnumerateFileSystemEntries(run).Any())
            {
                Directory.Delete(run);
            }
        }

        if (test.File is { } saved)
        {
            File.Delete(saved);
        }
    }

    // The path comes from a file, so only a folder directly in the runs' own folder counts.
    private string? RunFolder(string? picture)
    {
        if (picture is null || Path.GetDirectoryName(Path.GetFullPath(picture)) is not { } run)
        {
            return null;
        }

        var steps = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(folder))!, "steps");
        var name = Path.GetRelativePath(steps, run);
        return name is not ("." or "..") && !Path.IsPathRooted(name) && Path.GetFileName(name) == name ? run : null;
    }

    // 01.png, 02.png and so on.
    private static bool IsPicture(string name) =>
        Path.GetExtension(name) == ".png" && Path.GetFileNameWithoutExtension(name) is { Length: > 0 } number && number.All(char.IsAsciiDigit);

    /// <summary>Every run, newest first. Files that can't be read are skipped.</summary>
    public IReadOnlyList<PastTest> List()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(folder, "*.json").Select(Read).OfType<PastTest>()
            .OrderByDescending(t => t.When)];
    }

    private static PastTest? Read(string path)
    {
        try
        {
            // A file from something else can leave any of them out.
            return JsonSerializer.Deserialize<PastTest>(File.ReadAllText(path)) is { Name: not null, App: not null, Verdict: not null, Steps: not null } test
                && test.Steps.All(s => s?.Text is not null) && test.Talk?.All(t => t?.Text is not null) != false
                ? test with { File = path, Steps = [.. test.Steps.Select(WholeParts)] } : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    // A part with something missing is left out: the test still opens.
    private static PastStep WholeParts(PastStep step) => step.Parts is null
        ? step
        : step with { Parts = [.. step.Parts.Where(p => p is { Kind: not null, State: not null, Text: not null })] };
}
