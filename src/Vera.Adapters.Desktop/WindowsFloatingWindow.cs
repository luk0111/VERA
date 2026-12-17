using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Vera.Adapters.Desktop;

/// <summary>What a window of VERA's needs to float over the app being tested: clicks that go through it, and pictures that don't show it.</summary>
public static class WindowsFloatingWindow
{
    public static void LetClicksThrough(nint window, bool on)
    {
        // Another app's window only gets the click when the one above is layered too.
        var through = (int)(WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED);
        var style = PInvoke.GetWindowLong(new HWND(window), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        _ = PInvoke.SetWindowLong(new HWND(window), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, on ? style | through : style & ~(int)WINDOW_EX_STYLE.WS_EX_TRANSPARENT);
    }

    /// <summary>Does nothing before Windows 10 version 2004; the caller checks a picture.</summary>
    public static void LeaveOut(nint window, bool on) =>
        _ = PInvoke.SetWindowDisplayAffinity(new HWND(window), on ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE);
}
