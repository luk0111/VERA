using System.Globalization;

namespace Vera.Application;

/// <summary>
/// Names for what a run or a Find saves. The name is the time to the second; when that name is taken,
/// e.g. by a second run in the same second, it gets -2, -3 and so on, so nothing saved earlier is overwritten.
/// </summary>
internal static class OutputNames
{
    private const string TimeFormat = "yyyyMMdd-HHmmss";

    /// <summary>Creates and returns a new folder for one run's screenshots.</summary>
    public static string NewRunFolder(string outputDirectory, DateTime now)
    {
        var root = Path.GetFullPath(outputDirectory);
        var time = now.ToString(TimeFormat, CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var folder = Path.Combine(root, n == 1 ? time : $"{time}-{n}");
            if (!Directory.Exists(folder) && !File.Exists(folder))
            {
                Directory.CreateDirectory(folder);
                return folder;
            }
        }
    }

    /// <summary>Creates a new, empty screenshot file for one Find in <paramref name="folder"/> and returns its path.</summary>
    public static string NewFindFile(string folder, DateTime now)
    {
        var root = Path.GetFullPath(folder);
        Directory.CreateDirectory(root);
        var time = now.ToString(TimeFormat, CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(root, n == 1 ? $"find-{time}.png" : $"find-{time}-{n}.png");
            try
            {
                // CreateNew fails when the file is there, so two Finds can't both take the same name.
                using (new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                {
                }

                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
            }
        }
    }
}
