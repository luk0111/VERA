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

    // Remote Desktop's window classes (#156): the window, the part that shows the remote screen, and its viewport (scrollbars outside).
    private const string RemoteDesktopClass = "TscShellContainerClass";
    private const string RemotePictureClass = "UIContainerClass";
    private const string RemoteViewportClass = "UIMainClass";

    /// <summary>For Remote Desktop, only the part of the remote screen in view: no title bar, scrollbars or black borders (#156).</summary>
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

        var bounds = Of(r);
        if (ClassOf(handle) == RemoteDesktopClass)
        {
            var (picture, viewport) = RemoteParts(handle);
            bounds = RemotePicture(bounds, picture, viewport);
        }

        var (monitor, work) = Areas(handle);
        return DesktopAdapter.VisiblePart(bounds, ScreenArea(bounds, monitor, work));
    }

    /// <summary>
    /// The remote screen's part in view: the remote picture cut to the viewport. The whole window when there is no remote picture
    /// (still connecting, a sign-in prompt, disconnected) or it is out of view.
    /// </summary>
    internal static ScreenRect RemotePicture(ScreenRect frame, ScreenRect? picture, ScreenRect? viewport) =>
        picture is null || viewport is null ? frame : DesktopAdapter.VisiblePart(picture, viewport) ?? frame;

    // Remote Desktop's remote picture (window rectangle) and viewport (inner area, without its scrollbars), if they are showing.
    private static (ScreenRect? Picture, ScreenRect? Viewport) RemoteParts(HWND window)
    {
        ScreenRect? picture = null;
        ScreenRect? viewport = null;
        PInvoke.EnumChildWindows(window, (child, _) =>
        {
            if (!PInvoke.IsWindowVisible(child))
            {
                return true;
            }

            var name = ClassOf(child);
            if (picture is null && name == RemotePictureClass && PInvoke.GetWindowRect(child, out var r))
            {
                picture = Of(r);
            }
            else if (viewport is null && name == RemoteViewportClass && PInvoke.GetClientRect(child, out var inner))
            {
                var origin = new System.Drawing.Point(0, 0);
                if (PInvoke.ClientToScreen(child, ref origin))
                {
                    viewport = new ScreenRect(origin.X, origin.Y, inner.right - inner.left, inner.bottom - inner.top);
                }
            }

            return true;
        }, default);
        return (picture, viewport);
    }

    private static string ClassOf(HWND window)
    {
        Span<char> name = stackalloc char[256];
        int length;
        fixed (char* p = name)
        {
            length = PInvoke.GetClassName(window, p, name.Length);
        }

        return new string(name[..Math.Max(length, 0)]);
    }

    private static ScreenRect Of(RECT r) => new(r.left, r.top, r.right - r.left, r.bottom - r.top);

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
