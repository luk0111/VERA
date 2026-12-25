namespace Vera.Adapters.Mac;

/// <summary>
/// Keeps a window of VERA's above the app being tested, also when that app is in full screen, while VERA's pictures don't show it
/// (<see cref="MacScreenshotSource"/>). Everything here is called on the window's thread.
/// </summary>
public static class MacFloatingWindow
{
    // Above menus (101), so a picture of what is under the window still has the app's open menus.
    private const nint Level = 1000;

    // NSWindowCollectionBehavior: canJoinAllSpaces, stationary, ignoresCycle, fullScreenAuxiliary.
    private const nint Everywhere = (1 << 0) | (1 << 4) | (1 << 6) | (1 << 8);

    private const nint RegularApp = 0;
    private const nint AccessoryApp = 1;

    private static uint _leftOut;

    /// <summary>The window pictures leave out, as the window list numbers it; 0 when there is none.</summary>
    internal static uint LeftOut => Volatile.Read(ref _leftOut);

    /// <summary>
    /// Call before the window is made: macOS shows a window over another app's full screen only when its app isn't in the Dock then.
    /// </summary>
    public static void Begin() => SetPolicy(AccessoryApp);

    /// <summary>Puts VERA back in the Dock.</summary>
    public static void End()
    {
        LeaveOut(0, false);
        SetPolicy(RegularApp);
    }

    /// <param name="handle">The window, or the view in it.</param>
    public static void KeepOnTop(nint handle)
    {
        if (WindowOf(handle) is var window && window != 0)
        {
            ObjC.SendSetNumber(window, ObjC.Sel("setCollectionBehavior:"), Everywhere);
            ObjC.SendSetNumber(window, ObjC.Sel("setLevel:"), Level);
            ObjC.SendVoid(window, ObjC.Sel("orderFrontRegardless"));
        }
    }

    public static void LetClicksThrough(nint handle, bool on)
    {
        if (WindowOf(handle) is var window && window != 0)
        {
            ObjC.SendSetFlag(window, ObjC.Sel("setIgnoresMouseEvents:"), on ? (byte)1 : (byte)0);
        }
    }

    /// <summary>From here on pictures show what is under the window.</summary>
    public static void LeaveOut(nint handle, bool on)
    {
        var window = on ? WindowOf(handle) : 0;
        Volatile.Write(ref _leftOut, window == 0 ? 0 : (uint)ObjC.SendCount(window, ObjC.Sel("windowNumber")));
    }

    private static nint WindowOf(nint handle)
    {
        if (handle == 0)
        {
            return 0;
        }

        return ObjC.SendIsKind(handle, ObjC.Sel("isKindOfClass:"), ObjC.Class("NSWindow")) != 0 ? handle : ObjC.Send(handle, ObjC.Sel("window"));
    }

    private static void SetPolicy(nint policy) =>
        ObjC.SendSetNumber(ObjC.Send(ObjC.Class("NSApplication"), ObjC.Sel("sharedApplication")), ObjC.Sel("setActivationPolicy:"), policy);
}
