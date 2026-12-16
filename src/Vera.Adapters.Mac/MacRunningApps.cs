using Vera.Core;

namespace Vera.Adapters.Mac;

/// <summary>One window, as macOS's window list reports it.</summary>
/// <param name="Number">Names the window as long as it is open, whatever its title.</param>
/// <param name="Height">In points; 0 when unknown.</param>
internal sealed record MacWindowInfo(int ProcessId, string OwnerName, string Title, long Layer, long Number = 0, long Height = 0, ScreenRect? Bounds = null);

/// <summary>
/// Lists the apps in the Dock: those with a window, also when it is hidden, minimized or on another desktop, and those with none open.
/// It needs no permission, but window titles stay empty until VERA has macOS's screen recording permission.
/// </summary>
public sealed class MacRunningApps(MacPickedWindows? picked = null) : IRunningAppSource, IPickedWindows
{
    /// <summary>The layer of normal app windows. The menu bar, Dock and system overlays sit on others.</summary>
    private const long NormalWindowLayer = 0;

    // The window each app's row showed in the last list.
    private Dictionary<int, long> _shown = [];

    public IReadOnlyList<RunningAppInfo> List()
    {
        var dock = MacDockApps.List();
        var windows = Listed(dock);
        _shown = Shown(windows);
        return Pick(windows, Environment.ProcessId, dock);
    }

    // On the screen first, front to back, then the Dock apps' windows that aren't: hidden, minimized or on another desktop.
    // Without the Dock's list only what is on the screen, as system helpers have windows that aren't too.
    private static List<MacWindowInfo> Listed(Dictionary<int, string>? dock)
    {
        var onScreen = Windows(MacNative.WindowListOnScreenOnly);
        return dock is null ? onScreen : Combine(onScreen, Windows(MacNative.WindowListAll), dock);
    }

    /// <summary>Real windows only: an app keeps small helper windows off the screen too, such as an empty tab bar.</summary>
    internal const long SmallestWindow = 100;

    internal static List<MacWindowInfo> Combine(IReadOnlyList<MacWindowInfo> onScreen, IEnumerable<MacWindowInfo> all, IReadOnlyDictionary<int, string> dock)
    {
        var shown = onScreen.Select(w => w.Number).ToHashSet();
        return
        [
            .. onScreen,
            .. all.Where(w => !shown.Contains(w.Number) && dock.ContainsKey(w.ProcessId) && w.Layer == NormalWindowLayer
                && (w.Height >= SmallestWindow || !string.IsNullOrWhiteSpace(w.Title))),
        ];
    }

    /// <summary>The name without invisible marks: WhatsApp's starts with a left-to-right mark.</summary>
    internal static string CleanName(string name) =>
        new string([.. name.Where(ch => char.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.Format)]).Trim();

    public void Picked(int processId)
    {
        if (picked is not null && _shown.TryGetValue(processId, out var window))
        {
            // Also minimized windows and those on other desktops: they were there before, so they are not something the app opened later.
            picked.Remember(processId, window, Windows(MacNative.WindowListAll).Where(w => w.ProcessId == processId).Select(w => w.Number));
        }
    }

    public string? TitleOf(int processId) => TitleOf(processId, Listed(MacDockApps.List()), picked);

    /// <summary>The first title of the app's windows, front to back, without those the tester didn't pick.</summary>
    internal static string? TitleOf(int processId, IEnumerable<MacWindowInfo> windows, MacPickedWindows? picked)
    {
        var own = windows.Where(w => w.ProcessId == processId && w.Layer == NormalWindowLayer).ToList();
        var open = own.Select(w => w.Number).ToList();
        return own.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.Title) && picked?.IsAnother(processId, w.Number, open) != true)?.Title;
    }

    /// <summary>Where the app's front window is, in points; null when it has none. In full screen it is on a desktop of its own, so not on the screen yet.</summary>
    public static ScreenRect? PlaceOf(int processId) =>
        PlaceOf(processId, Windows(MacNative.WindowListOnScreenOnly)) ?? PlaceElsewhere(processId, Windows(MacNative.WindowListAll));

    // Not front to back, and with windows the tester never sees: the biggest one is the app's.
    internal static ScreenRect? PlaceElsewhere(int processId, IEnumerable<MacWindowInfo> windows) =>
        windows.Where(w => w.ProcessId == processId && w.Layer == NormalWindowLayer && w.Height >= SmallestWindow)
            .MaxBy(w => (long)(w.Bounds?.Width ?? 0) * (w.Bounds?.Height ?? 0))?.Bounds;

    internal static ScreenRect? PlaceOf(int processId, IEnumerable<MacWindowInfo> windows) =>
        windows.FirstOrDefault(w => w.ProcessId == processId && w.Layer == NormalWindowLayer && w.Height >= SmallestWindow)?.Bounds;

    private static List<MacWindowInfo> Windows(uint which)
    {
        var windows = new List<MacWindowInfo>();

        // Builds that aren't for Windows also run on Linux, which has no adapter yet.
        if (!OperatingSystem.IsMacOS())
        {
            return windows;
        }

        var list = MacNative.CGWindowListCopyWindowInfo(which | MacNative.WindowListExcludeDesktopElements, 0);
        if (list == IntPtr.Zero)
        {
            return windows;
        }

        try
        {
            var count = MacNative.CFArrayGetCount(list);
            for (nint i = 0; i < count; i++)
            {
                var window = MacNative.CFArrayGetValueAtIndex(list, i);
                var processId = MacNative.ReadNumber(Get(window, "kCGWindowOwnerPID"));
                var layer = MacNative.ReadNumber(Get(window, "kCGWindowLayer"));
                if (processId is { } id && layer is { } l)
                {
                    windows.Add(new MacWindowInfo(
                        (int)id,
                        MacNative.ReadString(Get(window, "kCGWindowOwnerName")) ?? "",
                        MacNative.ReadString(Get(window, "kCGWindowName")) ?? "",
                        l,
                        MacNative.ReadNumber(Get(window, "kCGWindowNumber")) ?? 0,
                        Side(window, "Height"),
                        new ScreenRect((int)Side(window, "X"), (int)Side(window, "Y"), (int)Side(window, "Width"), (int)Side(window, "Height"))));
                }
            }
        }
        finally
        {
            MacNative.CFRelease(list);
        }

        return windows;
    }

    /// <summary>The window whose title an app's row shows: its first with a title, else its first. The list comes front to back.</summary>
    internal static Dictionary<int, long> Shown(IEnumerable<MacWindowInfo> windows) =>
        windows
            .Where(w => w.Layer == NormalWindowLayer && w.Number != 0)
            .GroupBy(w => w.ProcessId)
            .ToDictionary(app => app.Key, app => (app.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.Title)) ?? app.First()).Number);

    /// <summary>
    /// Keeps one row per app, with the first window that has a title. The list comes front to back, so that is the app's front window.
    /// Then the Dock's apps with no window open, so the tester sees they are running; VERA says it can't read them until a window is open.
    /// </summary>
    internal static IReadOnlyList<RunningAppInfo> Pick(IEnumerable<MacWindowInfo> windows, int ownProcessId, IReadOnlyDictionary<int, string>? dock = null)
    {
        List<RunningAppInfo> apps =
        [
            .. windows
                .Where(w => w.Layer == NormalWindowLayer && w.ProcessId != ownProcessId && !string.IsNullOrWhiteSpace(CleanName(w.OwnerName)))
                .GroupBy(w => w.ProcessId)
                .Select(app => new RunningAppInfo(
                    app.Key,
                    dock?.GetValueOrDefault(app.Key) is { Length: > 0 } name ? name : CleanName(app.First().OwnerName),
                    app.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.Title))?.Title ?? "")),
        ];
        var listed = apps.Select(a => a.ProcessId).ToHashSet();
        apps.AddRange((dock ?? new Dictionary<int, string>()).Where(d => d.Key != ownProcessId && !listed.Contains(d.Key) && d.Value.Length > 0).Select(d => new RunningAppInfo(d.Key, d.Value, "")));
        return apps;
    }

    private static long Side(IntPtr window, string side) =>
        MacNative.ReadNumber(MacNative.CFDictionaryGetValue(Get(window, "kCGWindowBounds"), MacNative.Key(side))) ?? 0;

    private static IntPtr Get(IntPtr window, string key) => MacNative.CFDictionaryGetValue(window, MacNative.Key(key));
}
