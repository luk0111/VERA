using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Vera.Desktop.Services;

namespace Vera.Desktop.Views;

/// <summary>VERA's icon on the screen, on top of other apps: a click opens VERA, a drag moves the icon.</summary>
public partial class IconWindow : Window
{
    private const int Side = 48;

    // A hand that shakes this little still clicks.
    private const int Shake = 4;

    // Where the mouse and the icon were when the button went down; null when it isn't down.
    private (PixelPoint Mouse, PixelPoint Icon)? _held;
    private bool _dragging;

    // The window that was in front before the menu opened; 0 when there is none to give the front back to.
    private nint _front;

    public IconWindow()
    {
        InitializeComponent();
        Face.PointerPressed += OnDown;
        Face.PointerMoved += OnMove;
        Face.PointerReleased += OnUp;
        // E.g. a dialog of the system took the mouse away.
        Face.PointerCaptureLost += (_, _) => LetGo();
        Face.ContextMenu!.Opening += (_, _) => OnMenuOpening();
        Face.ContextMenu.Closed += (_, _) => OnMenuClosed();
        Opened += (_, _) =>
        {
            // After opening: Avalonia sets the window's style while it opens it.
            FloatingNative.NoFocus(Native);
            KeepOnTop();
        };
    }

    /// <summary>Clicked: opens VERA, or hides her.</summary>
    public event EventHandler? Pressed;

    /// <summary>A drag ended, with the icon at this place.</summary>
    public event EventHandler<PixelPoint>? Moved;

    /// <summary>Chosen in the menu: opens VERA and never hides her.</summary>
    public event EventHandler? OpenVera;

    public event EventHandler? OpenFull;

    /// <summary>The menu is about to open, which can put the icon itself in front: the last moment to see which app was.</summary>
    public event EventHandler? MenuOpening;

    public event EventHandler? HideIcon;

    public event EventHandler? Quit;

    /// <summary>Where the icon is, in the units of <see cref="Window.Position"/>.</summary>
    public PixelRect Place => new(Position, PixelSize.FromSize(new Size(Side, Side), DesktopScaling));

    private nint Native => TryGetPlatformHandle()?.Handle ?? 0;

    /// <summary>Above VERA's own window too, which covers the icon where there is no room beside it.</summary>
    public void KeepOnTop() => FloatingNative.KeepOnTop(Native);

    private void OnDown(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
        {
            return;
        }

        e.Pointer.Capture(Face);
        _held = (this.PointToScreen(e.GetPosition(this)), Position);
        _dragging = false;
    }

    // Moved by hand: the computer's own way of dragging a window would give it the focus.
    private void OnMove(object? sender, PointerEventArgs e)
    {
        if (_held is not var (mouse, icon))
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            // The button came up where VERA couldn't see it.
            LetGo();
            return;
        }

        var now = this.PointToScreen(e.GetPosition(this));
        var (x, y) = (now.X - mouse.X, now.Y - mouse.Y);
        var shake = Shake * DesktopScaling;
        _dragging |= (x * x) + (y * y) > shake * shake;
        if (_dragging)
        {
            Position = new PixelPoint(icon.X + x, icon.Y + y);
        }
    }

    private void OnUp(object? sender, PointerReleasedEventArgs e)
    {
        if (_held is null || e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased)
        {
            return;
        }

        var click = !_dragging;
        LetGo();
        if (click)
        {
            Pressed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void LetGo()
    {
        var dragged = _held is not null && _dragging;
        _held = null;
        _dragging = false;
        if (dragged)
        {
            Moved?.Invoke(this, Position);
        }
    }

    // A menu closes when its window stops being the active one, and a click on the icon doesn't make it that (NoFocus).
    // Not on a Mac: there it puts all of VERA in front, and nothing gives the front back.
    private void OnMenuOpening()
    {
        MenuOpening?.Invoke(this, EventArgs.Empty);
        if (!OperatingSystem.IsMacOS())
        {
            _front = FloatingNative.Front();
            Activate();
        }
    }

    // Still active, so neither another app was clicked nor VERA opened: the app that was in front gets the keyboard back.
    private void OnMenuClosed()
    {
        if (IsActive)
        {
            FloatingNative.BringBack(_front);
        }

        _front = 0;
    }

    private void OnOpen(object? sender, RoutedEventArgs e) => OpenVera?.Invoke(this, EventArgs.Empty);

    private void OnOpenFull(object? sender, RoutedEventArgs e) => OpenFull?.Invoke(this, EventArgs.Empty);

    private void OnHideIcon(object? sender, RoutedEventArgs e) => HideIcon?.Invoke(this, EventArgs.Empty);

    private void OnQuit(object? sender, RoutedEventArgs e) => Quit?.Invoke(this, EventArgs.Empty);
}
