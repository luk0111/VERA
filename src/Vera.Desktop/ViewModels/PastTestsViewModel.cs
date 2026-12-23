using System.Globalization;

using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A test that ran before.</summary>
public sealed class PastRow(PastTest test, Action<PastTest> open, Func<PastTest, Task> again, Func<PastTest, Task> delete)
{
    public PastTest Test { get; } = test;

    public string Name => Test.Name;

    public Ending Ending { get; } = EndingOf.Test(test);

    public string Details { get; } = $"{Words.AppName(test.App)} · {EndingOf.Headline(EndingOf.Test(test))} · {When(test.When)}";

    public Command OpenCommand => field ??= new Command(() => open(Test));

    public Command AgainCommand => field ??= new Command(() => again(Test));

    public Command DeleteCommand => field ??= new Command(() => delete(Test));

    private static string When(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        return local.Date == DateTime.Today
            ? local.ToString("'today' HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
    }
}

/// <summary>The tests that ran before, newest first.</summary>
public sealed class PastTestsViewModel : ObservableObject
{
    /// <summary>More than this is a list nobody reads; the files stay.</summary>
    private const int Most = 50;

    private readonly AppViewModel _app;
    private IReadOnlyList<PastRow> _past = [];
    private string? _notice;

    public PastTestsViewModel(AppViewModel app)
    {
        _app = app;
        Load();
    }

    public IReadOnlyList<PastRow> Past
    {
        get => _past;
        private set
        {
            if (Set(ref _past, value))
            {
                Raise(nameof(IsEmpty));
            }
        }
    }

    public bool IsEmpty => Past.Count == 0;

    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    public Command DeleteAllCommand => field ??= new Command(async () =>
    {
        // Also the ones too old to be shown.
        var all = _app.Vera.Past.List();
        await DeleteAsync(all, all.Count == 1 ? "Delete your past test?" : $"Delete all {all.Count} past tests?");
    });

    private void Load() => Past = [.. _app.Vera.Past.List().Take(Most).Select(t => new PastRow(t, Open, Again, t => DeleteAsync([t], $"Delete \"{Words.Short(t.Name)}\"?")))];

    private async Task DeleteAsync(IReadOnlyList<PastTest> tests, string question)
    {
        Notice = null;
        if (!await _app.AskAsync($"{question} The result, the conversation and the pictures are gone for good.", "Delete", "Keep"))
        {
            return;
        }

        try
        {
            foreach (var test in tests)
            {
                _app.Vera.Past.Delete(test);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice = "VERA couldn't delete everything. Close what may have its files open, then try again.";
        }

        Load();
    }

    private void Open(PastTest test) => _app.Show(new ResultViewModel(_app, test, session: null));

    // The steps are shown first: the app has to be where the test starts, and only the tester knows that.
    private async Task Again(PastTest test) => Notice = await RunAgainAsync(_app, test);

    /// <summary>
    /// Opens a past test's steps, ready to run; or says why that can't be done. A test that stopped before its last steps were written starts again from
    /// what the tester asked: the steps it has could pass without testing anything. Asks first when another test is being made.
    /// </summary>
    internal static async Task<string?> RunAgainAsync(AppViewModel app, PastTest test)
    {
        var steps = test.Commands();
        if (steps is null && !test.Unfinished)
        {
            return "VERA can't read the steps of that test any more. Write the test again.";
        }

        var name = Words.AppName(test.App);
        if (app.Vera.Apps().FirstOrDefault(a => a.Name == test.App) is not { } running)
        {
            return $"{name} isn't open. Open {name} first, then choose Run again.";
        }

        await app.LeaveTestAsync(async () =>
        {
            var session = await app.Vera.OpenAsync(running);
            var talk = new Conversation(test.Talk);
            if (steps is null || test.Unfinished)
            {
                var kept = TestKeeper.KeptOf(test, app.Vera.Saved) is { Steps.Count: > 0 } saved ? new StepsViewModel(app, session, saved) : null;
                var write = new WriteTestViewModel(app, session, test.Name, "This test stopped before all its steps were written, so VERA has to write them again.", talk, kept);
                await write.LoadAsync();
                app.GoOn(test, talk, write);
                return;
            }

            app.GoOn(test, talk, new StepsViewModel(app, session, test.Name, new TestPlan(steps, LookAgain: false, test.ProposedByVera, test.Sheet)));
        });
        return null;
    }
}
