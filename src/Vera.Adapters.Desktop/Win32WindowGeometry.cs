using Vera.Core;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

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

        return DesktopAdapter.VisiblePart(new ScreenRect(r.left, r.top, r.right - r.left, r.bottom - r.top), DesktopAdapter.MonitorOf(window));
    }

    public bool IsMinimized(nint window) => PInvoke.IsIconic(new HWND(window));

    public Task<bool> BringToFrontAsync(nint window, CancellationToken ct) => _foreground.BringToFrontAsync(window, ct);

    public string Title(nint window) => ProcessWindows.TitleOf(new HWND(window));
}
