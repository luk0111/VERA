using Vera.Core;

namespace Vera.Application;

/// <summary>
/// Picks the adapter for an app from how VERA should look at it (<see cref="AppTarget.Mode"/>) and what it is (<see cref="AppTarget.Platform"/>),
/// instead of one fixed adapter: the operating system's list of elements, or the picture of the screen.
/// </summary>
public static class AdapterChooser
{
    /// <param name="thisSystem">Makes the Windows or Mac adapter, a new one each time.</param>
    /// <param name="screen">Makes the adapter that reads the picture of the screen (Windows and macOS), a new one each time; null where it isn't built.</param>
    /// <param name="picked">Told every app an adapter is picked for, before the pick; on Windows it tells the input layer the app window (#158).</param>
    /// <exception cref="NotSupportedException">(From the returned function) The app is read as a picture but there is no screen adapter.</exception>
    public static Func<AppTarget, IAppAdapter> Create(Func<IAppAdapter> thisSystem, Func<IAppAdapter>? screen = null, Action<AppTarget>? picked = null)
    {
        ArgumentNullException.ThrowIfNull(thisSystem);
        return target =>
        {
            ArgumentNullException.ThrowIfNull(target);
            picked?.Invoke(target);
            if (target.Mode != InteractionMode.Vision && target.Platform != AppPlatform.Screen)
            {
                return thisSystem();
            }

            return screen is null ? throw new NotSupportedException("Pure Computer Vision isn't available on this system.") : screen();
        };
    }
}
