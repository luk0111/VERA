using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

using Vera.Core;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>VERA's window. During a test it moves beside the app when there is room, and back afterwards.</summary>
public partial class MainWindow : Window
{
    private const double RunWidth = 390;
    private const double SmallRunHeight = 300;
    private const double OpenRunHeight = 760;

    private static readonly TimeSpan TickTime = TimeSpan.FromSeconds(1);

    private readonly AppViewModel _app;
    private readonly Func<RunningAppInfo, ScreenRect?> _placeOf;
    private readonly DispatcherTimer _timer;
    private (PixelPoint Position, Size Size, WindowState State)? _before;
    private RunViewModel? _run;

    // For the XAML loader and the IDE previewer.
    public MainWindow()
        : this(null!, _ => null)
    {
    }

    /// <param name="placeOf">Where the app's window is: in pixels on Windows, in points on a Mac.</param>
    public MainWindow(AppViewModel app, Func<RunningAppInfo, ScreenRect?> placeOf)
    {
        (_app, _placeOf) = (app, placeOf);
        DataContext = app;
        InitializeComponent();
        _timer = new DispatcherTimer(TickTime, DispatcherPriority.Background, (_, _) => Tick());
        if (app is null)
        {
            return;
        }

        app.PropertyChanged += OnAppChanged;
        _timer.Start();
        Closed += (_, _) =>
        {
            // Closing VERA must not leave a test clicking in the app.
            _timer.Stop();
            _run?.Stop();
        };
    }

    private void Tick()
    {
        switch (_app.Page)
        {
            case RunViewModel run:
                run.Tick();
                break;
            case WriteTestViewModel write:
                write.Tick();
                break;
        }
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppViewModel.Page):
                FollowRun(_app.Page as RunViewModel);
                break;
            case nameof(AppViewModel.HasQuestion) when _app.HasQuestion:
                // The app being tested may be in front of VERA. VERA raises it again itself before the next step.
                Activate();
                Dispatcher.UIThread.Post(() => NoButton.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
                break;
        }
    }

    private void FollowRun(RunViewModel? run)
    {
        if (_run is not null)
        {
            _run.PropertyChanged -= OnRunChanged;
            Activate(); // The test is over: show how it went.
        }

        _run = run;
        if (run is not null)
        {
            run.PropertyChanged += OnRunChanged;
            MoveBeside(run);
        }
        else if (_before is { } before)
        {
            (Position, Width, Height, WindowState) = (before.Position, before.Size.Width, before.Size.Height, before.State);
            _before = null;
        }
    }

    private void OnRunChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunViewModel.ShowsDetails) && sender is RunViewModel run && _before is not null)
        {
            MoveBeside(run);
        }
    }

    private void MoveBeside(RunViewModel run)
    {
        if (_placeOf(run.App) is not { } app)
        {
            return;
        }

        // The window's own units: a Mac counts in points, Windows in pixels.
        var scale = DesktopScaling;
        var place = BesideApp.Find(
            new PixelRect(app.X, app.Y, app.Width, app.Height), [.. Screens.All.Select(s => s.WorkingArea)],
            (int)(RunWidth * scale), (int)((run.ShowsDetails ? OpenRunHeight : SmallRunHeight) * scale));
        if (place is not { } found)
        {
            // It stays where it is, and the app comes in front of it.
            return;
        }

        _before ??= (Position, ClientSize, WindowState);
        WindowState = WindowState.Normal;
        (Width, Height) = (found.Width / scale, found.Height / scale);
        Position = found.Position;
    }
}
