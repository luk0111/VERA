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

/// <summary>"What do you want to test?": the running apps.</summary>
public sealed class PickAppViewModel : ObservableObject
{
    private readonly AppViewModel _app;
    private IReadOnlyList<AppTile> _apps = [];

    /// <param name="notice">Why the tester is back here, when they didn't ask for it.</param>
    public PickAppViewModel(AppViewModel app, string? notice = null)
    {
        _app = app;
        Notice = notice;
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

    public string? Notice { get; }

    /// <summary>For the app picked next.</summary>
    public LookViewModel Look => field ??= new LookViewModel(_app.Vera);

    public Command RefreshCommand => field ??= new Command(Refresh);

    private void Refresh()
    {
        Apps = [.. _app.Vera.Apps().OrderBy(a => Words.AppName(a.Name), StringComparer.CurrentCultureIgnoreCase).Select(a => new AppTile(a, _app.WriteTestAsync))];
    }
}
