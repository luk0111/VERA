using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>
/// Where an app's window is and how to bring it up, from the system itself without reading its elements: Win32 on Windows, the Accessibility API on macOS.
/// A fake stands in for it in tests. Shared with the macOS project, which links this file.
/// </summary>
internal interface IWindowGeometry
{
    /// <summary>The window to look at, picked like the system adapter picks it.</summary>
    /// <exception cref="NotSupportedException">The target has no process id.</exception>
    /// <exception cref="InvalidOperationException">The process is gone or has no window.</exception>
    nint Find(AppTarget target);

    /// <summary>
    /// The part of the window on the screen, in the units <c>IScreen.ScreenshotAreaAsync</c> takes: physical pixels on Windows, points on macOS.
    /// Null when none of it is on the screen.
    /// </summary>
    /// <exception cref="InvalidOperationException">The window is gone.</exception>
    ScreenRect? VisibleBounds(nint window);

    bool IsMinimized(nint window);

    /// <summary>On Windows a minimized window is restored first (#155); on macOS it is left minimized and not brought up.</summary>
    /// <returns>False when the window was already in front or left minimized, true when it was brought there.</returns>
    /// <exception cref="InvalidOperationException">The system refused to bring it to the front.</exception>
    Task<bool> BringToFrontAsync(nint window, CancellationToken ct);

    string Title(nint window);

    /// <summary>Lets go of what <see cref="Find"/> holds on to for the window. Nothing to do on Windows.</summary>
    void Release(nint window);
}
