using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>
/// VERA's window. While VERA works in the app being tested, a see-through <see cref="FloatingWindow"/> takes its place, at one side of the app.
/// Otherwise an <see cref="IconWindow"/> is on the screen, which opens this window small beside it and hides it again.
/// </summary>
public partial class MainWindow : Window
{
    private const double NarrowWidth = 760;
    private const double FloatWidth = 390;
    private const double WritingHeight = 264;
    private const double StepHeight = 320; // The step VERA is on, with room for one text that wraps.
    private const double OpenBesideHeight = 760;
    private const double OpenOverHeight = 560;
    private const double SmallWindowWidth = 420;
    private const double SmallWindowHeight = 640;

    private static readonly TimeSpan TickTime = TimeSpan.FromSeconds(1);

    private readonly AppViewModel _app;
    private readonly Func<RunningAppInfo, ScreenRect?> _placeOf;
    private readonly FloatingScreen? _screen;
    private readonly DispatcherTimer _timer;
    private FloatingWindow? _floating;

    // What the floating window was last placed for, and over which app.
    private (ObservableObject Doing, RunningAppInfo App)? _placed;
    private IconWindow? _icon;

    // How the window was before it opened small beside the icon; null while it isn't small.
    private (PixelPoint Position, Size Size, WindowState State)? _full;

    // What a minimized window goes back to.
    private WindowState _unminimized;
    private bool _isOpening;
    private ObservableObject? _followed;
    private bool _isClosed;
    private bool _isAsking;
    private bool _mayClose;

    // The key of a shortcut that is held down.
    private Key? _held;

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

        app.PickReportFile = PickReportFileAsync;
        app.OpenFile = OpenFileAsync;

        // Only the icons when there is little room.
        SizeChanged += (_, e) => Menu.Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
        app.PropertyChanged += OnAppChanged;

        // Before the text box or the button that has the keyboard, which would take the key for itself.
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyLetGo, RoutingStrategies.Tunnel);

        // A window that is left or put away doesn't hear that the key came up.
        Deactivated += (_, _) => _held = null;
        Opened += (_, _) => ShowOrHideIcon();

        // A click on this window puts it above the icon.
        Activated += (_, _) => _icon?.KeepOnTop();
        _timer.Start();
        Closed += (_, _) =>
        {
            // Closing VERA must not leave a test clicking in the app, nor start the next one of a row.
            _timer.Stop();
            _isClosed = true;
            app.StopRunning();
            app.StopReports();
            app.LeavePage();
            StopFloating();
            CloseIcon();

            // Not waited for: with VERA gone nothing takes pictures.
            Unwatched.Start(app.Vera.ClearNoticeAsync(CancellationToken.None));
        };
    }

    /// <summary>VERA's icon; null while there is none.</summary>
    internal IconWindow? IconShown => _icon;

    /// <summary>Not when the computer shuts down, which must not wait for VERA. Nor when the app itself ends: that is a forced restart, or <see cref="OnShutdownRequested"/> has asked.</summary>
    internal static bool AsksFirst(WindowCloseReason reason, bool canCloseNow) =>
        !canCloseNow && reason is not (WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown);

    /// <summary>Cmd+Q on a Mac, or Quit in the Dock. Asked here, because after this the icon and the floating window close whatever this window says.</summary>
    internal void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs e) =>
        e.Cancel |= StaysToAsk(ReadsAsShutdown(() => IsOSShutdown(e)) ? WindowCloseReason.OSShutdown : WindowCloseReason.WindowClosing);

    internal static bool ReadsAsShutdown(Func<bool> isOSShutdown)
    {
        try
        {
            return isOSShutdown();
        }
        catch (MissingMethodException)
        {
            // Renamed by an update: VERA still asks and quits, only a Mac's shutdown then waits for the answer.
            return false;
        }
    }

    /// <summary>What opens a file with the computer's own program for it. The path is never part of a command line, so nothing in it is read as one.</summary>
    internal static ProcessStartInfo OpenerOf(string path) =>
        OperatingSystem.IsWindows() ? new ProcessStartInfo(path) { UseShellExecute = true } : new ProcessStartInfo("/usr/bin/open", [path]);

    private bool IsOnScreen => IsVisible && WindowState != WindowState.Minimized;

    /// <summary>A click on the icon opens VERA small beside it, or hides it when it already is.</summary>
    internal Task ToggleFromIconAsync()
    {
        if (!_isOpening && _full is not null && IsOnScreen)
        {
            Hide();
            return Task.CompletedTask;
        }

        return OpenFromIconAsync(ShowSmall);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible)
        {
            _held = null;
        }

        if (change.Property == WindowStateProperty && WindowState != WindowState.Minimized)
        {
            _unminimized = WindowState;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        e.Cancel |= StaysToAsk(e.CloseReason);
    }

    // The only thing that tells Cmd+Q from the Mac's own shutdown, and Avalonia keeps it to itself.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_IsOSShutdown")]
    private static extern bool IsOSShutdown(ShutdownRequestedEventArgs e);

    // True when VERA stays open for now, because it asks first.
    private bool StaysToAsk(WindowCloseReason reason)
    {
        // Without an app it is the IDE's preview.
        if (_mayClose || _app is null || !AsksFirst(reason, _app.CanCloseNow))
        {
            // When nobody was asked, e.g. because the computer shuts down, the draft is all that stays.
            _app?.KeepDraft();
            return false;
        }

        Unwatched.Start(AskToCloseAsync());
        return true;
    }

    private KeyModifiers CommandKey => this.GetPlatformSettings()?.HotkeyConfiguration.CommandModifiers ?? KeyModifiers.Control;

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        if (Shortcuts.Find(e.Key, e.KeyModifiers, CommandKey) is not { } shortcut)
        {
            return;
        }

        // Held down it says the same again and again: that is one press, whatever the first one did.
        if (e.Key == _held)
        {
            e.Handled = true;
            return;
        }

        _held = e.Key;

        // The keys of a page's Go button never put a new line in its box. Under a question they press the answer that has the keyboard.
        var isGoButtons = shortcut is Shortcut.Go && _app is { Page: WriteTestViewModel or StepsViewModel, HasQuestion: false };

        // While a step is dragged, the page is about to be in another order than it shows.
        var done = !this.GetVisualDescendants().OfType<StepsView>().Any(v => v.IsDragging) && _app.Do(shortcut);

        // Else a key that did nothing is left to what has the keyboard.
        e.Handled = done || isGoButtons;
        if (done && shortcut is Shortcut.Search)
        {
            GoToSearch();
        }
    }

    // A Mac may not say that a letter came up while Cmd was held, so letting go of Cmd ends the press too.
    private void OnKeyLetGo(object? sender, KeyEventArgs e)
    {
        var isCommand = CommandKey is KeyModifiers.Meta ? e.Key is Key.LWin or Key.RWin : e.Key is Key.LeftCtrl or Key.RightCtrl;
        if (e.Key == _held || isCommand)
        {
            _held = null;
        }
    }

    // The box may only just have been shown.
    private void GoToSearch()
    {
        UpdateLayout();
        var box = this.GetVisualDescendants().OfType<UserControl>().FirstOrDefault(v => v.DataContext == _app.Page)?.FindControl<TextBox>("SearchBox");
        box?.Focus(NavigationMethod.Tab);
        box?.SelectAll();
    }

    // The computer's own dialog also asks before a file is written over.
    private async Task<string?> PickReportFileAsync(string name)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a report",
            SuggestedFileName = name,
            DefaultExtension = "html",
            FileTypeChoices = [new FilePickerFileType("Web page") { Patterns = ["*.html"], AppleUniformTypeIdentifiers = ["public.html"], MimeTypes = ["text/html"] }],
            ShowOverwritePrompt = true,
        });
        return file is null ? null : file.TryGetLocalPath() ?? throw new IOException("Choose a folder on this computer.");
    }

    private static Task OpenFileAsync(string path)
    {
        // A Mac doesn't tell VERA when it can't.
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The file isn't there any more.");
        }

        using var opened = Process.Start(OpenerOf(path));
        return Task.CompletedTask;
    }

    private async Task AskToCloseAsync()
    {
        if (_floating is null)
        {
            // Else nobody would see the question: the window can be put away, or behind another one.
            Action show = IsOnScreen ? ShowInFront : _full is null ? ShowFull : ShowSmall;
            show();
        }

        if (_isAsking)
        {
            return;
        }

        _isAsking = true;
        try
        {
            // The computer can have shut down meanwhile: that leaves the draft.
            if (await _app.MayCloseAsync() && !_isClosed)
            {
                _app.DropUnsaved();
                _mayClose = true;

                // Not right here: when there was nothing to wait for, VERA is still in the middle of saying that it stays open.
                Dispatcher.UIThread.Post(Close);
            }
        }
        finally
        {
            _isAsking = false;
        }
    }

    private async Task OpenFromIconAsync(Action show)
    {
        if (_isOpening)
        {
            return;
        }

        _isOpening = true;
        try
        {
            // Before VERA's own window comes in front of it.
            var front = _app.Vera.InFront();
            show();
            await _app.OpenFromIconAsync(front);
        }
        finally
        {
            _isOpening = false;
        }
    }

    private void ShowSmall()
    {
        var state = _unminimized;
        LeaveState();
        _full ??= (Position, new Size(Width, Height), state);
        Topmost = true;
        ShowBesideIcon();
        ShowInFront();
    }

    private void ShowFull()
    {
        if (_full is { } full)
        {
            _full = null;
            Topmost = false;
            LeaveState();
            Position = full.Position;
            (Width, Height) = (full.Size.Width, full.Size.Height);
            Show();

            // Again: one hidden while it was maximized opens at the place it had before that.
            Position = full.Position;

            // Now, not later: a maximized window goes back to the size it had just before.
            UpdateLayout();
            WindowState = full.State;
        }
        else
        {
            WindowState = _unminimized;
        }

        ShowInFront();
    }

    // Neither minimized nor maximized, so the window has its own place and size. A window minimized while it was maximized is maximized first.
    private void LeaveState()
    {
        WindowState = _unminimized;
        WindowState = WindowState.Normal;
    }

    private void ShowInFront()
    {
        Show();
        Activate();
        _icon?.KeepOnTop();
    }

    private void ShowBesideIcon()
    {
        PlaceBesideIcon();
        Show();

        // Again, for the same reason as the full window.
        PlaceBesideIcon();
    }

    private void PlaceBesideIcon()
    {
        var screens = WorkingAreas();
        if (_icon is null || screens.Count == 0)
        {
            return;
        }

        // Of the icon's screen; this window may still be on another one. The place includes the title bar, the size doesn't.
        var scale = _icon.DesktopScaling;
        var frame = FrameSize is { } all ? all - ClientSize : default;
        var place = BesideIcon.Panel(
            _icon.Place, screens, (int)((SmallWindowWidth + frame.Width) * scale), (int)((SmallWindowHeight + frame.Height) * scale));
        Position = place.Position;
        (Width, Height) = ((place.Width / scale) - frame.Width, (place.Height / scale) - frame.Height);
    }

    private List<PixelRect> WorkingAreas() => [.. Screens.All.Select(s => s.WorkingArea)];

    private void ShowOrHideIcon()
    {
        if (_app.FloatingIcon)
        {
            ShowIcon();
            return;
        }

        CloseIcon();
        LeaveSmall();
    }

    // Only the icon can show a hidden window, or make a small one big again.
    private void LeaveSmall()
    {
        if (_full is not null)
        {
            ShowFull();
        }
    }

    private void ShowIcon()
    {
        if (_icon is not null)
        {
            return;
        }

        var icon = new IconWindow();
        _icon = icon;
        icon.Pressed += (_, _) => Unwatched.Start(ToggleFromIconAsync());
        icon.OpenVera += (_, _) => Unwatched.Start(OpenFromIconAsync(ShowSmall));
        icon.OpenFull += (_, _) => OpenFull();
        icon.MenuOpening += (_, _) => _app.Vera.NoteFront();
        icon.HideIcon += (_, _) => _app.FloatingIcon = false;
        icon.Quit += (_, _) => Close();
        icon.Moved += (_, to) =>
        {
            // A drag that ends because VERA takes the icon away has no place to keep.
            if (_icon == icon)
            {
                Unwatched.Start(_app.Vera.ChangeAsync(s => s with { IconX = to.X, IconY = to.Y }));
            }
        };
        var isShutdown = false;
        icon.Closing += (_, e) => isShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        icon.Closed += (_, _) =>
        {
            // Not by VERA, e.g. by another program.
            if (_icon == icon)
            {
                _icon = null;
                if (!isShutdown)
                {
                    LeaveSmall();
                }
            }
        };
        PlaceIcon(icon);
        icon.Show();

        // Its size in pixels is only known on its own screen.
        PlaceIcon(icon);
    }

    private void PlaceIcon(IconWindow icon)
    {
        var screens = WorkingAreas();
        if (screens.Count == 0)
        {
            return;
        }

        var settings = _app.Vera.Settings;
        var size = icon.Place.Width;
        icon.Position = settings is { IconX: { } x, IconY: { } y }
            ? BesideIcon.Keep(new PixelPoint(x, y), screens, size)
            : BesideIcon.Start(Screens.Primary?.WorkingArea ?? screens[0], size);
    }

    private void CloseIcon()
    {
        var icon = _icon;
        _icon = null;
        icon?.Close();
    }

    // Behind other windows VERA only comes forward; from nowhere it opens as with a click.
    private void OpenFull()
    {
        if (IsOnScreen)
        {
            ShowFull();
        }
        else
        {
            Unwatched.Start(OpenFromIconAsync(ShowFull));
        }
    }

    private void Tick()
    {
        _app.KeepDraft();
        if (_icon is not null)
        {
            _app.Vera.NoteFront();
        }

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
            case nameof(AppViewModel.FloatingIcon) when _floating is null:
                ShowOrHideIcon();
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
                Float(run, run.App, run.ShowsDetails ? OpenBesideHeight : StepHeight, run.ShowsDetails ? OpenOverHeight : StepHeight);
                break;
            case WriteTestViewModel { IsWorking: true } write:
                Float(write, write.App, WritingHeight, WritingHeight);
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

    private void Float(ObservableObject doing, RunningAppInfo app, double besideHeight, double overHeight)
    {
        // The window's own units: a Mac counts in points, Windows in pixels.
        var scale = DesktopScaling;
        var screens = WorkingAreas();

        // An app whose place can't be known is most likely where VERA is.
        var over = _placeOf(app) is { } place ? new PixelRect(place.X, place.Y, place.Width, place.Height)
            : Screens.ScreenFromWindow(this)?.WorkingArea ?? screens.FirstOrDefault();
        var width = (int)(FloatWidth * scale);
        var found = BesideApp.Find(over, screens, width, (int)(besideHeight * scale))
            ?? BesideApp.Over(over, screens, width, (int)(overHeight * scale));
        var isNew = _floating is null;

        // The next test of a row, in the same app window: the tester may have dragged VERA out of the way.
        var stays = !isNew && _placed is { } last && last.Doing != doing && (last.App.ProcessId, last.App.Window) == (app.ProcessId, app.Window);
        _placed = (doing, app);
        try
        {
            if (_floating is null)
            {
                // The app's pictures must not show it.
                CloseIcon();
                FloatingNative.Begin();
                _floating = new FloatingWindow(_app, doing);
                if (_screen is not null)
                {
                    _screen.Window = _floating;
                }

                Hide();
            }

            _floating.Follow(doing);
            (_floating.Width, _floating.Height) = (found.Width / scale, found.Height / scale);
            if (!stays)
            {
                _floating.Position = found.Position;
            }

            if (!_floating.IsVisible)
            {
                _floating.Show();
            }
        }
        catch when (isNew)
        {
            // Without it nothing of VERA would be on the screen.
            BringBack();
            throw;
        }
    }

    private void StopFloating()
    {
        if (_floating is not null)
        {
            BringBack();
        }
    }

    // The icon and this window as they were, in place of the floating window, which may not have been made.
    private void BringBack()
    {
        var floating = _floating;
        _floating = null;
        if (_screen is not null)
        {
            _screen.Window = null;
        }

        floating?.Close();
        FloatingNative.End();
        if (_isClosed)
        {
            return;
        }

        ShowOrHideIcon();
        if (_full is not null)
        {
            LeaveState();
            ShowBesideIcon();
        }
        else
        {
            // Windows would show it as VERA last set it, not as the tester maximized or restored it since.
            WindowState = _unminimized;
            Show();
        }
    }
}
