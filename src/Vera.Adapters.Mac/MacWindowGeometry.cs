using System.Diagnostics;

using Vera.Adapters.Desktop;
using Vera.Core;

namespace Vera.Adapters.Mac;

/// <summary>
/// Where a Mac app's window is and how to bring it up, for Pure Computer Vision (<see cref="ScreenAdapter"/>): the Accessibility API is asked only
/// about the window itself (position, size, title, minimized), never about the elements inside it. Bounds are in screen points, as
/// <see cref="MacScreen.ScreenshotAreaAsync"/> takes them. One instance per adapter: it holds the app it was started on.
/// </summary>
/// <param name="picked">The window the tester picked, when the app has several; null uses the app's main window.</param>
internal sealed class MacWindowGeometry(MacPickedWindows? picked = null) : IWindowGeometry
{
    internal const string WindowGone = "The app is closed or has no window open. Open one in the app, then try again.";
    internal const string AccessibilityMissing =
        "VERA can't find app windows yet. In System Settings, open Privacy & Security > Accessibility, turn on the app you started VERA from (Terminal or Rider), then restart it.";

    /// <summary>How long an unresponsive app can hold up one question.</summary>
    private const float AppTimeoutSeconds = 2;

    private IntPtr _app;

    /// <returns>The window's Accessibility element, held until <see cref="Release"/>.</returns>
    /// <exception cref="NotSupportedException">The target has no process id.</exception>
    /// <exception cref="InvalidOperationException">The process is gone or has no window, or VERA has no Accessibility permission.</exception>
    public nint Find(AppTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.ProcessId is not { } processId)
        {
            throw new NotSupportedException("Starting an app is not supported yet. Pick a running app.");
        }

        try
        {
            using var process = Process.GetProcessById(processId);
        }
        catch (ArgumentException e)
        {
            throw new InvalidOperationException(WindowGone, e);
        }

        if (!OperatingSystem.IsMacOS() || !MacNative.AccessibilityAllowedOrPrompt())
        {
            throw new InvalidOperationException(AccessibilityMissing);
        }

        ReleaseApp();
        _app = MacNative.AXUIElementCreateApplication(processId);
        _ = MacNative.AXUIElementSetMessagingTimeout(_app, AppTimeoutSeconds);
        var window = MacWindows.Copy(_app, processId, picked, AppTimeoutSeconds);
        if (window == IntPtr.Zero)
        {
            ReleaseApp();
            throw new InvalidOperationException(WindowGone);
        }

        return window;
    }

    /// <summary>The window's bounds in points. macOS keeps windows on the screen, so they are not cut to it.</summary>
    /// <exception cref="InvalidOperationException">The window is gone.</exception>
    public ScreenRect? VisibleBounds(nint window) =>
        MacWindows.ReadBounds(window) is { Width: > 0, Height: > 0 } bounds ? bounds : throw new InvalidOperationException(WindowGone);

    public bool IsMinimized(nint window) => MacAdapter.ReadBool(window, "AXMinimized") == true;

    // A minimized window is left alone: the adapter refuses it, so the app isn't made frontmost for nothing.
    public Task<bool> BringToFrontAsync(nint window, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(!IsMinimized(window) && MacWindows.BringToFront(_app, window));
    }

    public string Title(nint window) => MacAdapter.ReadString(window, "AXTitle") ?? "";

    public void Release(nint window)
    {
        if (window != 0)
        {
            MacNative.CFRelease(window);
        }

        ReleaseApp();
    }

    private void ReleaseApp()
    {
        if (_app != IntPtr.Zero)
        {
            MacNative.CFRelease(_app);
            _app = IntPtr.Zero;
        }
    }
}
