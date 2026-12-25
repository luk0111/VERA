using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>What VERA is doing, in a see-through window on top of everything while the app being tested is in front.</summary>
public partial class FloatingWindow : Window, IFloatingWindow
{
    // The screen has to be drawn without the window before a picture is taken.
    private static readonly TimeSpan UntilDrawn = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan UntilApplied = TimeSpan.FromMilliseconds(30);

    private readonly AppViewModel? _app;
    private bool _isAsking;

    // For the XAML loader and the IDE previewer.
    public FloatingWindow() => InitializeComponent();

    public FloatingWindow(AppViewModel app, ObservableObject doing)
    {
        _app = app;
        DataContext = app;
        InitializeComponent();
        Follow(doing);
        Handle.PointerPressed += (_, e) => BeginMoveDrag(e);
        app.PropertyChanged += OnAppChanged;
        Closed += (_, _) => app.PropertyChanged -= OnAppChanged;
        Opened += (_, _) => FloatingNative.KeepOnTop(Native);
    }

    public ScreenRect Place => Dispatcher.UIThread.Invoke(() => OnScreen(new Rect(ClientSize)));

    public ScreenRect Mark => Dispatcher.UIThread.Invoke(() =>
        OnScreen(new Rect(Label.TranslatePoint(default, this) ?? default, Label.Bounds.Size)));

    /// <summary>Shows what VERA is doing now, e.g. the next test of a row.</summary>
    internal void Follow(ObservableObject doing) => Doing.Content = doing;

    /// <summary>Closed by the tester, not by VERA or the computer.</summary>
    internal static bool IsTestersClose(WindowCloseReason reason, bool isProgrammatic) => reason == WindowCloseReason.WindowClosing && !isProgrammatic;

    // E.g. Alt+F4: without this window nothing could stop the test any more.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        if (IsTestersClose(e.CloseReason, e.IsProgrammatic))
        {
            e.Cancel = true;
            Unwatched.Start(StopAsync());
        }
    }

    // What VERA is doing ends; then this window closes by itself.
    private async Task StopAsync()
    {
        switch (_app?.Page)
        {
            case RunViewModel run when !_isAsking:
                _isAsking = true;
                try
                {
                    await run.AskToStopAsync();
                }
                finally
                {
                    _isAsking = false;
                }

                break;
            case WriteTestViewModel { IsWorking: true } write:
                // Nothing is lost: the text stays.
                write.BackCommand.Execute();
                break;
        }
    }

    private nint Native => TryGetPlatformHandle()?.Handle ?? 0;

    public Task LeaveOutAsync(bool yes) => DoAsync(() => FloatingNative.LeaveOut(Native, yes), UntilApplied);

    public Task ShowAsync(bool yes) => DoAsync(() => Everything.Opacity = yes ? 1 : 0, yes ? TimeSpan.Zero : UntilDrawn);

    public Task LetClicksThroughAsync(bool yes) => DoAsync(() => FloatingNative.LetClicksThrough(Native, yes), yes ? UntilApplied : TimeSpan.Zero);

    private static async Task DoAsync(Action action, TimeSpan wait)
    {
        await Dispatcher.UIThread.InvokeAsync(action);
        await Task.Delay(wait).ConfigureAwait(false);
    }

    // Windows counts in pixels, a Mac in points.
    private ScreenRect OnScreen(Rect part)
    {
        var scale = DesktopScaling;
        return new ScreenRect(
            Position.X + (int)(part.X * scale), Position.Y + (int)(part.Y * scale), (int)(part.Width * scale), (int)(part.Height * scale));
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppViewModel.HasQuestion) && _app?.HasQuestion == true)
        {
            Activate();
        }
    }
}
