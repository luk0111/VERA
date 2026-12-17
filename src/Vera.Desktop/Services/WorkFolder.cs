namespace Vera.Desktop.Services;

/// <summary>Where VERA keeps runs, past tests and what it remembers: all are folders under the current one.</summary>
internal static class WorkFolder
{
    /// <summary>
    /// The folder VERA was started in from a terminal, like the terminal app, so both see the same runs. Opened with a double click, that is the disk's root
    /// or the app's own folder, where nothing should be written: then <paramref name="own"/>.
    /// </summary>
    public static string Choose(string current, string appFolder, string own)
    {
        var here = Path.TrimEndingDirectorySeparator(Path.GetFullPath(current));
        var app = Path.TrimEndingDirectorySeparator(Path.GetFullPath(appFolder));
        var isRoot = Path.GetPathRoot(here) is { } root && Path.TrimEndingDirectorySeparator(root) == here;
        return isRoot || here == app || here.StartsWith(app + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? own : here;
    }
}
