using System.Globalization;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>One running app.</summary>
public sealed class AppTile(RunningAppInfo app, Func<RunningAppInfo, Task> pick)
{
    public RunningAppInfo App { get; } = app;

    public string Name { get; } = Words.AppName(app.Name);

    /// <summary>The window's title, which tells two windows of one app apart.</summary>
    public string Title { get; } = app.WindowTitle;

    public string Letter { get; } = Words.AppName(app.Name)[..1].ToUpperInvariant();

    public Command PickCommand => field ??= new Command(() => pick(App));
}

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

/// <summary>"What do you want to test?": the running apps, and the tests that ran before.</summary>
public sealed class PickAppViewModel : ObservableObject
{
    /// <summary>More than this is a list nobody reads; the files stay.</summary>
    private const int MostPast = 20;

    private readonly AppViewModel _app;
    private IReadOnlyList<AppTile> _apps = [];
    private string? _notice;

    /// <param name="notice">Why the tester is back here, when they didn't ask for it.</param>
    public PickAppViewModel(AppViewModel app, string? notice = null)
    {
        _app = app;
        _notice = notice;
        Past = [.. app.Vera.Past.List().Take(MostPast).Select(t => new PastRow(t, Open, Again))];
        Refresh();
    }

    public IReadOnlyList<AppTile> Apps
    {
        get => _apps;
        private set
        {
            if (Set(ref _apps, value))
            {
                Raise(nameof(HasNoApps));
            }
        }
    }

    public bool HasNoApps => Apps.Count == 0;

    public IReadOnlyList<PastRow> Past { get; }

    public bool HasPast => Past.Count > 0;

    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    public Command RefreshCommand => field ??= new Command(Refresh);

    private void Refresh()
    {
        Apps = [.. _app.Vera.Apps().OrderBy(a => Words.AppName(a.Name), StringComparer.CurrentCultureIgnoreCase).Select(a => new AppTile(a, _app.WriteTestAsync))];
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

        app.Show(new StepsViewModel(app, await app.Vera.OpenAsync(running), test.Name, new TestPlan(steps, LookAgain: false, test.ProposedByVera)));
        return null;
    }
}
