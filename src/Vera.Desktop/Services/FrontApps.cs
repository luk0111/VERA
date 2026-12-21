using Vera.Core;

namespace Vera.Desktop.Services;

/// <summary>Says which app of the list a window in front belongs to.</summary>
internal static class FrontApps
{
    /// <summary>The app in front now, else the one in front before it, e.g. when a dialog is up; null when neither is in the list.</summary>
    public static RunningAppInfo? Match(IReadOnlyList<RunningAppInfo> apps, FrontWindow? now, FrontWindow? before) =>
        Find(apps, now) ?? Find(apps, before);

    // Apps on Windows have a window handle; on a Mac they have none, and a front window is named by its process id.
    private static RunningAppInfo? Find(IReadOnlyList<RunningAppInfo> apps, FrontWindow? front) =>
        front is null ? null : apps.FirstOrDefault(a => a.Window != 0 ? a.Window == front.Id : a.ProcessId == front.Id);
}
