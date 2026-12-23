using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>One test of a row, and how it went.</summary>
public sealed class SeriesRow
{
    private readonly Action? _open;

    /// <param name="ran">The run.</param>
    /// <param name="notSaved">Why the run isn't in the past tests; null when it is.</param>
    internal SeriesRow(SavedTest test, PastTest ran, string? notSaved, Action open)
        : this(test)
    {
        (Ending, Ran, _open) = (EndingOf.Test(ran), ran, open);
        Details = $"{AppName} · {EndingOf.Headline(EndingOf.Test(ran))}{(notSaved is null ? "" : $" · {notSaved}")}";
    }

    /// <param name="why">Why it didn't run.</param>
    internal SeriesRow(SavedTest test, string why)
        : this(test) => (NotRun, Details) = (why, $"Not run · {why}");

    /// <summary>One VERA couldn't finish with: there is no result to open.</summary>
    internal static SeriesRow Broken(SavedTest test, string why)
    {
        // For a report: all that is known of it.
        var ran = new PastTest(AppViewModel.TaskOf(test), test.App, DateTimeOffset.Now, nameof(Verdict.Inconclusive), [], test.ProposedByVera, Problem: why) { Title = test.Name };
        var row = new SeriesRow(test) { Ending = EndingOf.Test(ran), Ran = ran };
        row.Details = $"{row.AppName} · {why}";
        return row;
    }

    private SeriesRow(SavedTest test) => (Name, AppName) = (SavedRow.NameOf(test), Words.AppName(test.App));

    /// <summary>On one line.</summary>
    public string Name { get; }

    /// <summary>Null when it didn't run.</summary>
    public Ending? Ending { get; private init; }

    public string Details { get; private set; } = "";

    /// <summary>Null when it didn't run.</summary>
    internal PastTest? Ran { get; private init; }

    /// <summary>Why it didn't run; null when it did.</summary>
    internal string? NotRun { get; }

    /// <summary>Opens the result, when there is one.</summary>
    public Command OpenCommand => field ??= new Command(() => _open?.Invoke(), () => _open is not null);

    internal string AppName { get; }
}

/// <summary>How a row of tests went. Also runs them, one after another.</summary>
/// <param name="tests">The saved tests to run, in order.</param>
public sealed class SeriesViewModel(AppViewModel app, IReadOnlyList<SavedTest> tests) : ObservableObject
{
    /// <summary>e.g. <c>3 of 4 passed</c>, of those the tester asked for: after an error not all of them have a row.</summary>
    public string Headline => $"{Passed} of {tests.Count} passed";

    /// <summary>The apps that were tested, or should have been.</summary>
    public string Apps => string.Join(", ", Rows.Select(r => r.AppName).Distinct());

    public Ending Ending => Passed == tests.Count ? Ending.Passed
        : Running.IsStopping ? Ending.Stopped
        : Rows.Any(r => r.Ending == Ending.Problem) ? Ending.Problem
        : Ending.Unfinished;

    /// <summary>All of them once the row is over, also those that didn't run.</summary>
    public IReadOnlyList<SeriesRow> Rows => _rows;

    /// <summary>The same tests, as they are saved by then.</summary>
    public Command RunAgainCommand => field ??= new Command(() => app.RunRowAsync(tests));

    /// <summary>All of them as one file to share.</summary>
    public ReportViewModel Report => field ??= new ReportViewModel(
        app,
        () => (Rows is [var only] ? only.Name : $"{Rows.Count} tests", Rows.Select(r => r.Ran?.When).FirstOrDefault(w => w is not null) ?? DateTimeOffset.Now),

        // Read again: a name given in the past tests meanwhile shows.
        () => ([.. Rows.Select(r => r.Ran).OfType<PastTest>().Select(t => app.Vera.Past.Find(t.File) ?? t)],
            [.. Rows.Where(r => r.NotRun is not null).Select(r => (r.Name, r.NotRun!)),
                // An error can end the row early: the rest have no line.
                .. tests.Skip(Rows.Count).Select(t => (SavedRow.NameOf(t), "VERA stopped before this test."))]));

    internal Running Running { get; } = new(app);

    private int Passed => Rows.Count(r => r.Ending == Ending.Passed);

    private readonly List<SeriesRow> _rows = [];

    // The test that shows, also between two tests: its page still says that VERA is stopping.
    private RunViewModel? _shown;

    internal async Task RunAsync()
    {
        foreach (var test in tests)
        {
            _rows.Add(await RunAsync(test, $"Test {_rows.Count + 1} of {tests.Count}"));
        }

        _shown?.Unfollow();
    }

    private async Task<SeriesRow> RunAsync(SavedTest test, string inRow)
    {
        const string Stopped = "You stopped the tests.";
        if (Running.IsStopping)
        {
            return new SeriesRow(test, Stopped);
        }

        // Only now: the tests before took a while, and another window can have changed or deleted it.
        if (app.Vera.Saved.Find(test.Id) is not { } now)
        {
            return new SeriesRow(test, app.Vera.Saved.Exists(test.Id) ? SavedOpener.Unreadable : SavedOpener.Gone);
        }

        RunViewModel run;
        try
        {
            // The same for its app, which can have been closed and opened again.
            if (app.Vera.Apps().FirstOrDefault(a => a.Name == now.App) is not { } running)
            {
                return new SeriesRow(now, $"{Words.AppName(now.App)} isn't open.");
            }

            if (now.LookAgain || now.Steps.All(string.IsNullOrWhiteSpace))
            {
                return new SeriesRow(now, "VERA has to write its steps first: open it and press Make the steps.");
            }

            if (now.Commands() is not { } steps)
            {
                return new SeriesRow(now, "A step can't be read: open the test and fix it.");
            }

            var session = await app.Vera.OpenAsync(running);
            if (Running.IsStopping)
            {
                return new SeriesRow(now, Stopped);
            }

            run = new RunViewModel(app, session, now, steps, Running) { InRow = inRow };
            app.Show(run);
            _shown?.Unfollow();
            _shown = run;
        }
#pragma warning disable CA1031 // Whatever it is, the tests after this one can still run.
        catch (Exception e)
#pragma warning restore CA1031
        {
            return new SeriesRow(now, ModelErrors.Describe(e, app.Vera.Model));
        }

        try
        {
            var (ran, notSaved) = await run.RunToEndAsync();

            // Read again: a star or a name given in the past tests meanwhile shows.
            ResultViewModel Open() => new(app, app.Vera.Past.Find(ran.File) ?? ran, session: null, notSaved);

            // One that isn't in the past tests keeps its page: only that knows what its Save changed.
            ResultViewModel? kept = null;
            return new SeriesRow(now, ran, notSaved, () => app.Show(ran.File is null ? kept ??= Open() : Open()));
        }
#pragma warning disable CA1031 // Whatever it is, the tests after this one can still run.
        catch (Exception e)
#pragma warning restore CA1031
        {
            return SeriesRow.Broken(now, ModelErrors.Describe(e, app.Vera.Model));
        }
    }
}
