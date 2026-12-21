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

/// <summary>Remembers the window of the last app seen in front.</summary>
internal sealed class FrontMemory(Func<IReadOnlyList<RunningAppInfo>> apps)
{
    private FrontWindow? _seen;

    /// <summary>The last window seen that is an app of the list; null before one was.</summary>
    public FrontWindow? App { get; private set; }

    public void Note(FrontWindow? front)
    {
        // Listing the apps is slow next to reading the front window, so the same window isn't looked up again.
        if (front is null || front == _seen)
        {
            return;
        }

        _seen = front;

        // A dialog, the desktop or the taskbar isn't in the list, and must not replace the app.
        if (FrontApps.Match(apps(), front, null) is not null)
        {
            App = front;
        }
    }
}
