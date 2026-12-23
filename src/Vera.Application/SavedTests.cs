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
    public IReadOnlyList<StepCommand>? Commands() => StepLines.Commands(Steps);
}

/// <summary>Keeps the tester's saved tests and drafts as files in one folder, one per test. Two windows of VERA can use the same folder.</summary>
public sealed class SavedTests(string folder) : IDisposable
{
    /// <summary>Beside the past tests.</summary>
    public const string DefaultFolder = "runs/saved";

    // After the draft's own name.
    private const string Mark = ".open";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // A file held open beside each draft taken. The system lets go of it when VERA ends, also when it crashes.
    private readonly Dictionary<string, FileStream> _taken = [];

    /// <summary>Writes over the file of <see cref="SavedTest.Id"/>, or a new one without it. Returns the test with its Id.</summary>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written to.</exception>
    public SavedTest Save(SavedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        Directory.CreateDirectory(folder);
        var text = JsonSerializer.Serialize(test, Options);
        if (PathOf(test.Id) is not { } path)
        {
            return test with { Id = Path.GetFileNameWithoutExtension(WholeFile.WriteNew(folder, test.When, text)) };
        }

        WholeFile.Write(path, text);
        return test;
    }

    /// <summary>Gives a saved test another name. Its <see cref="SavedTest.When"/> stays: a draft of it tells by that whether the test was changed since.</summary>
    /// <exception cref="FileNotFoundException">The file is gone: a deleted test must not come back.</exception>
    /// <exception cref="IOException">The file can't be read right now, or couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file can't be written to.</exception>
    public void Rename(string id, string name)
    {
        if (!Exists(id))
        {
            throw new FileNotFoundException("The saved test was deleted.", id);
        }

        var test = Find(id) ?? throw new IOException("The saved test can't be read right now. Try again in a moment.");

        // Another window can delete it right now, and it must not come back then either.
        WholeFile.Replace(PathOf(id)!, JsonSerializer.Serialize(test with { Name = name }, Options));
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

        Release(id);
    }

    /// <summary>Makes a draft this window's, until it is deleted or VERA ends.</summary>
    /// <returns>False when it is another window's, or gone.</returns>
    public bool Take(string id)
    {
        if (PathOf(id) is not { } path || !File.Exists(path))
        {
            return false;
        }

        var mark = path + Mark;
        if (_taken.ContainsKey(id) && File.Exists(mark))
        {
            return true;
        }

        // It was there and is gone, e.g. with the whole folder. First let go: that deletes the file of this name.
        Release(id);
        try
        {
            _taken[id] = new FileStream(mark, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without a mark, e.g. on a full disk, it is nobody else's.
            return !File.Exists(mark);
        }
    }

    /// <summary>Another window of VERA is writing this draft. Only looks: the draft isn't taken.</summary>
    public bool IsTakenElsewhere(string id)
    {
        if (PathOf(id) is not { } path || _taken.ContainsKey(id) || !File.Exists(path + Mark))
        {
            return false;
        }

        try
        {
            // Nobody holds the one that is left after a crash.
            using var free = new FileStream(path + Mark, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return File.Exists(path + Mark);
        }
    }

    /// <summary>Lets go of a draft it took; the draft stays.</summary>
    public void Release(string id)
    {
        if (_taken.Remove(id, out var mark))
        {
            mark.Dispose();
        }
    }

    /// <summary>Lets go of the drafts it took; they stay.</summary>
    public void Dispose()
    {
        foreach (var mark in _taken.Values)
        {
            mark.Dispose();
        }

        _taken.Clear();
    }

    /// <summary>Null when it is gone or can't be read, and for no Id.</summary>
    public SavedTest? Find(string? id) => PathOf(id) is { } path ? Read(path) : null;

    /// <summary>Its file is there, also when it can't be read right now.</summary>
    public bool Exists(string? id) => PathOf(id) is { } path && File.Exists(path);

    /// <summary>Every saved test and draft, newest first. What can't be read is skipped.</summary>
    public IReadOnlyList<SavedTest> List()
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }

        try
        {
            return [.. Directory.EnumerateFiles(folder, "*.json").Select(Read).OfType<SavedTest>()
                .OrderByDescending(t => t.When)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The front page reads it, and VERA must start without it too.
            return [];
        }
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
