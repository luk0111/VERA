using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>Where an app's window is and how to bring it up, from Windows itself without UI Automation. A fake stands in for it in tests.</summary>
internal interface IWindowGeometry
{
    /// <summary>The window to look at, picked like <see cref="DesktopAdapter.StartAsync"/> picks it.</summary>
    /// <exception cref="NotSupportedException">The target has no process id.</exception>
    /// <exception cref="InvalidOperationException">The process is gone or has no window.</exception>
    nint Find(AppTarget target);

    /// <summary>The part of the window on its monitor, in physical screen pixels. Null when none of it is on the screen.</summary>
    /// <exception cref="InvalidOperationException">The window is gone.</exception>
    ScreenRect? VisibleBounds(nint window);

    bool IsMinimized(nint window);

    /// <returns>False when the window was already in front, true when it was brought there.</returns>
    /// <exception cref="InvalidOperationException">Windows refused to bring it to the front.</exception>
    Task<bool> BringToFrontAsync(nint window, CancellationToken ct);

    string Title(nint window);
}
