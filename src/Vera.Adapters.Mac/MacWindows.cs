using Vera.Core;

namespace Vera.Adapters.Mac;

/// <summary>Finding, measuring and raising an app's window through the Accessibility API. Used by <see cref="MacAdapter"/> and <see cref="MacWindowGeometry"/>.</summary>
internal static class MacWindows
{
    /// <summary>
    /// The picked window of the app, or its main window when none was picked; zero when it has none. The caller releases it.
    /// The timeout set on the app covers only that element, so it is set on the window too: otherwise each question waits macOS's default (about 6 s).
    /// </summary>
    public static IntPtr Copy(IntPtr app, int processId, MacPickedWindows? picked, float timeoutSeconds)
    {
        var window = CopyPicked(app, processId, picked);
        if (window != IntPtr.Zero)
        {
            _ = MacNative.AXUIElementSetMessagingTimeout(window, timeoutSeconds);
        }

        return window;
    }

    /// <summary>The window's position and size in screen points; null when it doesn't say.</summary>
    public static ScreenRect? ReadBounds(IntPtr element)
    {
        if (ReadPair(element, "AXPosition", MacNative.AxValueCgPoint) is not { } position
            || ReadPair(element, "AXSize", MacNative.AxValueCgSize) is not { } size)
        {
            return null;
        }

        return new ScreenRect(
            (int)Math.Round(position.First),
            (int)Math.Round(position.Second),
            (int)Math.Round(size.First),
            (int)Math.Round(size.Second));
    }

    /// <summary>Makes the app frontmost and the window its main one, then raises it.</summary>
    /// <returns>True when something had to change, so the caller lets macOS redraw; false when it was already in front.</returns>
    public static bool BringToFront(IntPtr app, IntPtr window)
    {
        // Not the app's main window: another window of the app may cover it.
        var main = MacAdapter.ReadBool(window, "AXMain") != false;
        if (MacAdapter.ReadBool(app, "AXFrontmost") == true && main)
        {
            return false;
        }

        if (!main)
        {
            _ = MacNative.AXUIElementSetAttributeValue(window, MacNative.Key("AXMain"), MacNative.CfTrue());
        }

        _ = MacNative.AXUIElementSetAttributeValue(app, MacNative.Key("AXFrontmost"), MacNative.CfTrue());
        _ = MacNative.AXUIElementPerformAction(window, MacNative.Key("AXRaise"));
        return true;
    }

    // The picked window, the app's main window when there is none.
    private static IntPtr CopyPicked(IntPtr app, int processId, MacPickedWindows? picked)
    {
        var main = CopyMain(app);
        if (picked is null)
        {
            return main;
        }

        var windows = MacAdapter.Copy(app, "AXWindows");
        try
        {
            var open = new Dictionary<long, IntPtr>();
            for (nint i = 0; MacNative.IsArray(windows) && i < MacNative.CFArrayGetCount(windows); i++)
            {
                var window = MacNative.CFArrayGetValueAtIndex(windows, i);
                if (NumberOf(window) is { } number)
                {
                    open[number] = window;
                }
            }

            if (picked.Choose(processId, main == IntPtr.Zero ? null : NumberOf(main), open.Keys) is not { } chosen || !open.TryGetValue(chosen, out var copy))
            {
                return main;
            }

            // Kept before the list and the main window are let go: it can be the main window.
            copy = MacNative.CFRetain(copy);
            if (main != IntPtr.Zero)
            {
                MacNative.CFRelease(main);
            }

            return copy;
        }
        finally
        {
            if (windows != IntPtr.Zero)
            {
                MacNative.CFRelease(windows);
            }
        }
    }

    private static long? NumberOf(IntPtr window)
    {
        try
        {
            return MacNative._AXUIElementGetWindow(window, out var number) == MacNative.AxSuccess ? number : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    // Main window first; an app in the middle of launching may only list its windows.
    private static IntPtr CopyMain(IntPtr app)
    {
        if (MacAdapter.Copy(app, "AXMainWindow") is var main && main != IntPtr.Zero)
        {
            return main;
        }

        var windows = MacAdapter.Copy(app, "AXWindows");
        if (windows == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            return MacNative.IsArray(windows) && MacNative.CFArrayGetCount(windows) > 0
                ? MacNative.CFRetain(MacNative.CFArrayGetValueAtIndex(windows, 0))
                : IntPtr.Zero;
        }
        finally
        {
            MacNative.CFRelease(windows);
        }
    }

    private static MacNative.DoublePair? ReadPair(IntPtr element, string attribute, int type)
    {
        var value = MacAdapter.Copy(element, attribute);
        if (value == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return MacNative.AXValueGetValue(value, type, out var pair) ? pair : null;
        }
        finally
        {
            MacNative.CFRelease(value);
        }
    }
}
