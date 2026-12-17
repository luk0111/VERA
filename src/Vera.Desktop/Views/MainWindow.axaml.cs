using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>VERA's window. While VERA works in the app being tested, a see-through <see cref="FloatingWindow"/> takes its place, at one side of the app.</summary>
public partial class MainWindow : Window
{
    private const double NarrowWidth = 760;
    private const double FloatWidth = 390;
    private const double SmallHeight = 264;
    private const double OpenBesideHeight = 760;
    private const double OpenOverHeight = 560;

    private static readonly TimeSpan TickTime = TimeSpan.FromSeconds(1);

    private readonly AppViewModel _app;
    private readonly Func<RunningAppInfo, ScreenRect?> _placeOf;
    private readonly FloatingScreen? _screen;
    private readonly DispatcherTimer _timer;
    private FloatingWindow? _floating;
    private ObservableObject? _followed;
    private bool _isClosed;

    // For the XAML loader and the IDE previewer.
    public MainWindow()
        : this(null!, _ => null)
    {
    }

    /// <param name="placeOf">Where the app's window is: in pixels on Windows, in points on a Mac.</param>
    /// <param name="screen">What the test sees and clicks through, told about the floating window.</param>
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
            (_followed as RunViewModel)?.Stop();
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
            case SetupViewModel setup:
                setup.Tick();
                break;
            case SettingsViewModel settings:
                settings.Setup.Tick();
                break;
        }
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppViewModel.Page):
                Follow();
                break;
            case nameof(AppViewModel.HasQuestion) when _app.HasQuestion && _floating is null:
                // The app being tested may be in front of VERA. VERA raises it again itself before the next step.
                Activate();
                break;
        }
    }

    // While VERA writes the steps or runs them, the app is in front and the tester follows VERA in the floating window.
    private void Follow()
    {
        if (_followed is not null)
        {
            _followed.PropertyChanged -= OnFollowedChanged;
        }

        _followed = _app.Page is RunViewModel or WriteTestViewModel ? _app.Page : null;
        if (_followed is not null)
        {
            _followed.PropertyChanged += OnFollowedChanged;
        }

        FloatOrStop();
    }

    private void OnFollowedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RunViewModel.ShowsDetails) or nameof(WriteTestViewModel.IsWorking))
        {
            FloatOrStop();
        }
    }

    private void FloatOrStop()
    {
        switch (_followed)
        {
            case RunViewModel run:
                Float(run, run.App, run.ShowsDetails);
                break;
            case WriteTestViewModel { IsWorking: true } write:
                Float(write, write.App, isOpen: false);
                break;
            default:
                if (_floating is not null)
                {
                    StopFloating();
                    Activate(); // The steps are ready, or the test is over.
                }

                break;
        }
    }

    private void Float(ObservableObject doing, RunningAppInfo app, bool isOpen)
    {
        // The window's own units: a Mac counts in points, Windows in pixels.
        var scale = DesktopScaling;
        var screens = Screens.All.Select(s => s.WorkingArea).ToList();

        // An app whose place can't be known is most likely where VERA is.
        var over = _placeOf(app) is { } place ? new PixelRect(place.X, place.Y, place.Width, place.Height)
            : Screens.ScreenFromWindow(this)?.WorkingArea ?? screens.FirstOrDefault();
        var width = (int)(FloatWidth * scale);
        var found = BesideApp.Find(over, screens, width, (int)((isOpen ? OpenBesideHeight : SmallHeight) * scale))
            ?? BesideApp.Over(over, screens, width, (int)((isOpen ? OpenOverHeight : SmallHeight) * scale));
        if (_floating is null)
        {
            FloatingNative.Begin();
            _floating = new FloatingWindow(_app, doing);
            if (_screen is not null)
            {
                _screen.Window = _floating;
            }

            Hide();
        }

        (_floating.Width, _floating.Height) = (found.Width / scale, found.Height / scale);
        _floating.Position = found.Position;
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
