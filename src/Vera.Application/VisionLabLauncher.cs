using System.Diagnostics;

namespace Vera.Application;

/// <summary>Opens Vision Lab, the frame viewer, next to VERA, unless it is already open.</summary>
/// <param name="fileExists">Whether the Lab's program is there.</param>
/// <param name="isRunning">Whether a process with this name is running.</param>
/// <param name="start">Starts a program with one argument, given as it is (no quotes).</param>
public sealed class VisionLabLauncher(Func<string, bool> fileExists, Func<string, bool> isRunning, Action<string, string> start)
{
    private const string ProcessName = "Vera.Vision.Lab";

    /// <summary>A launcher that starts the real program.</summary>
    public static VisionLabLauncher Create() => new(
        File.Exists,
        name =>
        {
            var found = Process.GetProcessesByName(name);
            foreach (var process in found)
            {
                process.Dispose();
            }

            return found.Length > 0;
        },
        (exe, argument) => Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, ArgumentList = { argument } })?.Dispose());

    /// <returns>Null when the Lab was started or is already open; otherwise what went wrong, for the tester.</returns>
    public string? TryStart(string labExe, string framesFolder)
    {
        if (!fileExists(labExe))
        {
            return "Vision Lab wasn't found next to VERA.";
        }

        if (isRunning(ProcessName))
        {
            return null;
        }

        try
        {
            start(labExe, Path.GetFullPath(framesFolder));
            return null;
        }
#pragma warning disable CA1031 // Any failure to open the Lab is shown to the tester; VERA itself carries on.
        catch (Exception e)
#pragma warning restore CA1031
        {
            return e.Message;
        }
    }
}
