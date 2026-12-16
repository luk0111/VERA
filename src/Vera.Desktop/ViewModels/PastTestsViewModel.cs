using System.Globalization;

using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A test that ran before.</summary>
public sealed class PastRow(PastTest test, Action<PastTest> open, Func<PastTest, Task> again)
{
    public PastTest Test { get; } = test;

    public string Name => Test.Name;

    public Ending Ending { get; } = EndingOf.Test(test);

    public string Details { get; } = $"{Words.AppName(test.App)} · {EndingOf.Headline(EndingOf.Test(test))} · {When(test.When)}";

    public Command OpenCommand => field ??= new Command(() => open(Test));

    public Command AgainCommand => field ??= new Command(() => again(Test));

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
    private string? _notice;

    public PastTestsViewModel(AppViewModel app)
    {
        _app = app;
        Past = [.. app.Vera.Past.List().Take(Most).Select(t => new PastRow(t, Open, Again))];
    }

    public IReadOnlyList<PastRow> Past { get; }

    public bool IsEmpty => Past.Count == 0;

    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    private void Open(PastTest test) => _app.Show(new ResultViewModel(_app, test, session: null));

    // The steps are shown first: the app has to be where the test starts, and only the tester knows that.
    private async Task Again(PastTest test) => Notice = await RunAgainAsync(_app, test);

    /// <summary>Opens a past test's steps, ready to run; or says why that can't be done.</summary>
    internal static async Task<string?> RunAgainAsync(AppViewModel app, PastTest test)
    {
        if (test.Commands() is not { } steps)
        {
            return "VERA can't read the steps of that test any more. Write the test again.";
        }

        var name = Words.AppName(test.App);
        if (app.Vera.Apps().FirstOrDefault(a => a.Name == test.App) is not { } running)
        {
            return $"{name} isn't open. Open {name} first, then choose Run again.";
        }

        app.GoOn(test, new StepsViewModel(app, await app.Vera.OpenAsync(running), test.Name, new TestPlan(steps, LookAgain: false, test.ProposedByVera)));
        return null;
    }
}
