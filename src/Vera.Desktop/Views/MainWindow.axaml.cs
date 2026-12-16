using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>VERA's window. During a test it moves beside the app and back afterwards. Without room a see-through one floats over the app instead.</summary>
public partial class MainWindow : Window
{
    private const double NarrowWidth = 760;
    private const double RunWidth = 390;
    private const double SmallRunHeight = 300;
    private const double OpenRunHeight = 760;
    private const double SmallFloatHeight = 264;
    private const double OpenFloatHeight = 560;

    private static readonly TimeSpan TickTime = TimeSpan.FromSeconds(1);

    private readonly AppViewModel _app;
    private readonly Func<RunningAppInfo, ScreenRect?> _placeOf;
    private readonly FloatingScreen? _screen;
    private readonly DispatcherTimer _timer;
    private FloatingRunWindow? _floating;
    private (PixelPoint Position, Size Size, WindowState State)? _before;
    private RunViewModel? _run;
    private bool _isClosed;

    // For the XAML loader and the IDE previewer.
    public MainWindow()
        : this(null!, _ => null)
    {
    }

    /// <param name="placeOf">Where the app's window is: in pixels on Windows, in points on a Mac.</param>
    /// <param name="screen">What the test sees and clicks through, told about the window that floats over the app.</param>
    public MainWindow(AppViewModel app, Func<RunningAppInfo, ScreenRect?> placeOf, FloatingScreen? screen = null)
    {
        (_app, _placeOf, _screen) = (app, placeOf, screen);
        DataContext = app;
        InitializeComponent();
        _timer = new DispatcherTimer(TickTime, DispatcherPriority.Background, (_, _) => Tick());
        if (app is null)
        {
            return;
        }

        // Only the icons when there is little room.
        SizeChanged += (_, e) => Menu.Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
        app.PropertyChanged += OnAppChanged;
        _timer.Start();
        Closed += (_, _) =>
        {
            // Closing VERA must not leave a test clicking in the app.
            _timer.Stop();
            _isClosed = true;
            _run?.Stop();
            StopFloating();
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
            case nameof(AppViewModel.HasQuestion) when _app.HasQuestion && _floating is null:
                // The app being tested may be in front of VERA. VERA raises it again itself before the next step.
                Activate();
                break;
        }
    }

    private void FollowRun(RunViewModel? run)
    {
        if (_run is not null)
        {
            _run.PropertyChanged -= OnRunChanged;
            StopFloating();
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
        if (e.PropertyName == nameof(RunViewModel.ShowsDetails) && sender is RunViewModel run && (_before is not null || _floating is not null))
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
        if (_floating is not null || place is not { } found)
        {
            Float(run, new PixelRect(app.X, app.Y, app.Width, app.Height), scale);
            return;
        }

        _before ??= (Position, ClientSize, WindowState);
        WindowState = WindowState.Normal;
        (Width, Height) = (found.Width / scale, found.Height / scale);
        Position = found.Position;
    }

    private void Float(RunViewModel run, PixelRect app, double scale)
    {
        var place = BesideApp.Over(
            app, [.. Screens.All.Select(s => s.WorkingArea)], (int)(RunWidth * scale), (int)((run.ShowsDetails ? OpenFloatHeight : SmallFloatHeight) * scale));
        if (_floating is null)
        {
            FloatingNative.Begin();
            _floating = new FloatingRunWindow(_app, run);
            if (_screen is not null)
            {
                _screen.Window = _floating;
            }

            Hide();
        }

        (_floating.Width, _floating.Height) = (place.Width / scale, place.Height / scale);
        _floating.Position = place.Position;
        if (!_floating.IsVisible)
        {
            _floating.Show();
        }
    }

    private void StopFloating()
    {
        if (_floating is not { } floating)
        {
            return;
        }

        _floating = null;
        if (_screen is not null)
        {
            _screen.Window = null;
        }

        floating.Close();
        FloatingNative.End();
        if (!_isClosed)
        {
            Show();
        }
    }
}
