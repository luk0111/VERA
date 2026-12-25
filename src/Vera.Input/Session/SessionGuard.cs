using Microsoft.Extensions.Options;

using Vera.Input.Options;
using Vera.Input.Platform;

namespace Vera.Input.Session;

/// <summary>Runs before every screenshot and every input action, so nothing is captured from or sent to the wrong place.</summary>
public interface ISessionGuard
{
    /// <param name="captureBounds">The monitor screenshots come from; the RDP window has to cover it.</param>
    /// <exception cref="ScreenUnavailableException">The screen can't be used right now; the reason says why.</exception>
    void EnsureReady(ScreenRect captureBounds);

    /// <summary>
    /// The app under test's window, 0 for none; called each time VERA picks an adapter for an app. When it is an RDP window,
    /// the RDP checks run on it even with <c>Rdp.Enabled</c> off (#158).
    /// </summary>
    void UseAppWindow(nint window);
}

/// <summary>
/// Always checks that this session is shown on a screen and that the normal desktop (not the lock screen) has the input.
/// With <c>Rdp.Enabled</c>, or when the app under test is an RDP window, it also checks that the RDP window exists, isn't
/// minimized, is in front (<c>Rdp.RequireForeground</c>) and covers the capture area. A minimized RDP window doesn't give a
/// black frame (you see the local desktop), so the window itself has to be checked.
/// </summary>
internal sealed class SessionGuard(ISessionProbe probe, IOptions<VeraInputOptions> options) : ISessionGuard
{
    // The app under test's window when it is an RDP window, else 0. Set when an adapter is picked, read on the screenshot thread.
    private nint _rdpApp;

    public void UseAppWindow(nint window)
    {
        var isRdp = window != 0 && probe.FindWindows(options.Value.Rdp.WindowClass).Any(w => w.Handle == window);
        Volatile.Write(ref _rdpApp, isRdp ? window : 0);
    }

    public void EnsureReady(ScreenRect captureBounds)
    {
        if (probe.GetSessionState() != SessionState.Active)
        {
            throw new ScreenUnavailableException(
                ScreenUnavailableReason.NoInteractiveSession,
                "This Windows session isn't shown on a screen (it's disconnected), so there is nothing to capture or click.");
        }

        if (probe.GetInputDesktop() != InputDesktop.Default)
        {
            throw new ScreenUnavailableException(
                ScreenUnavailableReason.WorkstationLocked,
                "The VERA machine is locked, or the screen saver, a UAC prompt or Ctrl+Alt+Del is showing.");
        }

        var rdp = options.Value.Rdp;
        var app = Volatile.Read(ref _rdpApp);
        if (!rdp.Enabled && app == 0)
        {
            return;
        }

        var windows = probe.FindWindows(rdp.WindowClass);
        var foreground = probe.GetForegroundWindow();
        var window = app != 0 ? AppWindow(windows, app) : AnyWindow(windows, foreground, rdp.WindowClass);

        if (window.IsMinimized)
        {
            throw new ScreenUnavailableException(
                ScreenUnavailableReason.RdpWindowMinimized,
                "The RDP window is minimized. Screenshots would show the local desktop and clicks would land there.");
        }

        if (rdp.RequireForeground && window.Handle != foreground)
        {
            throw new ScreenUnavailableException(
                ScreenUnavailableReason.RdpWindowNotForeground,
                "Another window is in front of the RDP window, so input would go there. Click into the RDP window first.");
        }

        if (!Covers(window.Bounds, captureBounds))
        {
            throw new ScreenUnavailableException(
                ScreenUnavailableReason.RdpWindowNotCoveringScreen,
                $"The RDP window ({window.Bounds}) doesn't fill the capture monitor ({captureBounds}). Switch it to full screen on that monitor.");
        }
    }

    private static WindowState AppWindow(IReadOnlyList<WindowState> windows, nint app) =>
        windows.FirstOrDefault(w => w.Handle == app)
        ?? throw new ScreenUnavailableException(
            ScreenUnavailableReason.RdpWindowMissing, "The Remote Desktop window being tested was closed.");

    private static WindowState AnyWindow(IReadOnlyList<WindowState> windows, nint foreground, string windowClass)
    {
        if (windows.Count == 0)
        {
            throw new ScreenUnavailableException(
                ScreenUnavailableReason.RdpWindowMissing,
                $"No RDP window is open (window class '{windowClass}'). Start the RDP connection in full screen.");
        }

        return windows.FirstOrDefault(w => w.Handle == foreground)
            ?? windows.FirstOrDefault(w => !w.IsMinimized)
            ?? windows[0];
    }

    private static bool Covers(ScreenRect outer, ScreenRect inner) =>
        outer.Left <= inner.Left
        && outer.Top <= inner.Top
        && outer.Left + outer.Width >= inner.Left + inner.Width
        && outer.Top + outer.Height >= inner.Top + inner.Height;
}