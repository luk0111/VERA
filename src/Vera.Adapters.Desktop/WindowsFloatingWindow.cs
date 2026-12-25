using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Vera.Adapters.Desktop;

/// <summary>What a window of VERA's needs to float over the app being tested: clicks that go through it, and pictures that don't show it.</summary>
public static class WindowsFloatingWindow
{
    // HWND_TOPMOST, which CsWin32 has no name for.
    private static readonly HWND Topmost = new(-1);

    public static void LetClicksThrough(nint window, bool on)
    {
        // Another app's window only gets the click when the one above is layered too.
        var through = (int)(WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED);
        var style = PInvoke.GetWindowLong(new HWND(window), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        _ = PInvoke.SetWindowLong(new HWND(window), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, on ? style | through : style & ~(int)WINDOW_EX_STYLE.WS_EX_TRANSPARENT);
    }

    /// <summary>A click on the window doesn't bring it to the front, so the app being tested stays there.</summary>
    public static void NoFocus(nint window)
    {
        var style = PInvoke.GetWindowLong(new HWND(window), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        _ = PInvoke.SetWindowLong(new HWND(window), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style | (int)WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
    }

    /// <summary>In front of the other windows that stay on top: Windows puts the one used last above the rest.</summary>
    public static void KeepOnTop(nint window) =>
        _ = PInvoke.SetWindowPos(
            new HWND(window), Topmost, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    /// <summary>The window in front, of any app; 0 when there is none.</summary>
    public static nint Front() => PInvoke.GetForegroundWindow();

    /// <summary>Windows only allows it while one of VERA's windows is in front.</summary>
    public static void BringBack(nint window) => _ = PInvoke.SetForegroundWindow(new HWND(window));

    /// <summary>Does nothing before Windows 10 version 2004; the caller checks a picture.</summary>
    public static void LeaveOut(nint window, bool on) =>
        _ = PInvoke.SetWindowDisplayAffinity(new HWND(window), on ? WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE : WINDOW_DISPLAY_AFFINITY.WDA_NONE);
}
