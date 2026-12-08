using Vera.Core;

namespace Vera.Application;

/// <summary>
/// Picks the adapter for an app from how VERA should look at it (<see cref="AppTarget.Mode"/>) and what it is (<see cref="AppTarget.Platform"/>),
/// instead of one fixed adapter. Today only the operating system's list of elements can be read: the Windows or Mac adapter.
/// </summary>
public static class AdapterChooser
{
    /// <param name="thisSystem">Makes the Windows or Mac adapter, a new one each time.</param>
    public static Func<AppTarget, IAppAdapter> Create(Func<IAppAdapter> thisSystem)
    {
        ArgumentNullException.ThrowIfNull(thisSystem);
        return target =>
        {
            ArgumentNullException.ThrowIfNull(target);
            return target.Mode == InteractionMode.Vision || target.Platform == AppPlatform.Screen
                ? throw new NotSupportedException("The screen adapter isn't built yet.")
                : thisSystem();
        };
    }
}
