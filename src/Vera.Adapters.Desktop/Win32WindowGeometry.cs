using Vera.Core;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;

namespace Vera.Adapters.Desktop;

/// <summary>The window's place and state through plain Win32 calls.</summary>
internal sealed unsafe class Win32WindowGeometry : IWindowGeometry
{
    private readonly ForegroundSwitch _foreground = new(new Win32ForegroundApi());

    public nint Find(AppTarget target) => ProcessWindows.Find(target);

    public ScreenRect? VisibleBounds(nint window)
    {
        var handle = new HWND(window);

        // The frame as drawn, without the invisible borders Windows 10 and 11 add for resizing; the full rectangle if that can't be read.
        RECT r;
        if (PInvoke.DwmGetWindowAttribute(handle, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)).Failed
            && !PInvoke.GetWindowRect(handle, out r))
        {
            throw new InvalidOperationException(DesktopAdapter.WindowGone);
        }

        // A window that is being closed can still answer, with an empty size.
        if (r.right <= r.left || r.bottom <= r.top)
        {
            throw new InvalidOperationException(DesktopAdapter.WindowGone);
        }

        var bounds = new ScreenRect(r.left, r.top, r.right - r.left, r.bottom - r.top);
        var (monitor, work) = Areas(handle);
        return DesktopAdapter.VisiblePart(bounds, ScreenArea(bounds, monitor, work));
    }

    /// <summary>
    /// Where the window's picture may come from: the monitor without the taskbar, whose buttons the model would take for the app's;
    /// the whole monitor for a full-screen window, which covers the taskbar.
    /// </summary>
    internal static ScreenRect ScreenArea(ScreenRect window, ScreenRect monitor, ScreenRect workArea) =>
        DesktopAdapter.VisiblePart(window, monitor) == monitor ? monitor : workArea;

    private static (ScreenRect Monitor, ScreenRect Work) Areas(HWND window)
    {
        var monitor = PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(monitor, ref info))
        {
            throw new InvalidOperationException(DesktopAdapter.WindowOffScreen);
        }

        static ScreenRect Of(RECT r) => new(r.left, r.top, r.right - r.left, r.bottom - r.top);
        return (Of(info.rcMonitor), Of(info.rcWork));
    }

    public bool IsMinimized(nint window) => PInvoke.IsIconic(new HWND(window));

    public Task<bool> BringToFrontAsync(nint window, CancellationToken ct) => _foreground.BringToFrontAsync(window, ct);

    public string Title(nint window) => ProcessWindows.TitleOf(new HWND(window));

    /// <summary>A window handle needs no letting go.</summary>
    public void Release(nint window)
    {
    }
}
