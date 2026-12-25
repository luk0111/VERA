using System.Globalization;
using System.Text;

namespace Vera.Application;

// Every file is written beside its place first, so a full disk or a shutdown never leaves half a file.
internal static class WholeFile
{
    /// <summary>All of the text.</summary>
    public static string Read(string path)
    {
        using var reader = new StreamReader(Open(path));
        return reader.ReadToEnd();
    }

    /// <summary>To read it, while others can still replace or delete it: by default Windows lets nobody do that as long as it is open.</summary>
    public static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Writes over the file, or makes it.</summary>
    public static void Write(string path, string text) => Write(path, Text(text));

    /// <summary>The same for a file too big to keep in memory.</summary>
    /// <param name="write">When it fails, the file that was there stays as it was.</param>
    public static void Write(string path, Action<Stream> write) => Beside(path, write, temporary => File.Move(temporary, path, overwrite: true));

    /// <summary>Writes over a file that is there.</summary>
    /// <remarks>On macOS and Linux .NET looks and then moves, so a delete exactly in between isn't seen.</remarks>
    /// <exception cref="FileNotFoundException">It is gone, and stays gone.</exception>
    public static void Replace(string path, string text) => Beside(path, Text(text), temporary => Swap(temporary, path));

    /// <summary>Writes a new .json file named after the time, with -2, -3… when that is taken. Returns its path.</summary>
    public static string WriteNew(string folder, DateTimeOffset when, string text)
    {
        var name = when.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, name + ".json");
        Beside(path, Text(text), temporary =>
        {
            for (var i = 2; !TryMove(temporary, path); i++)
            {
                path = Path.Combine(folder, $"{name}-{i}.json");
            }
        });
        return path;
    }

    /// <summary>Gives the old file its name back, when a failed replace left it under the backup's.</summary>
    internal static void Restore(string path, string backup)
    {
        if (!File.Exists(path) && File.Exists(backup))
        {
            File.Move(backup, path);
        }
    }

    private static void Swap(string temporary, string path)
    {
        // Windows can fail half way, and without a backup the old file is then lost. Elsewhere a backup is a
        // hard link, which not every disk can make.
        var backup = OperatingSystem.IsWindows() ? $"{path}.{Guid.NewGuid():N}.bak" : null;
        try
        {
            File.Replace(temporary, path, backup);
        }
        catch when (backup is not null)
        {
            // When this fails too, the old file stays in the backup and the first error is the one to tell.
            Try(() => Restore(path, backup));
            throw;
        }

        // The test is saved by now, so a backup that is held open must not say otherwise.
        if (backup is not null)
        {
            Try(() => File.Delete(backup));
        }
    }

    private static void Try(Action tidy)
    {
        try
        {
            tidy();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    // False when the name is taken. Windows moves without overwriting in one step. Elsewhere File.Move looks first
    // and moves then, so two programs could both get through: the name is claimed first, which only one of them can.
    // No claim on Windows: a claim that another program is just deleting is refused there as "access denied".
    private static bool TryMove(string from, string to) =>
        OperatingSystem.IsWindows() ? TryMoveInOneStep(from, to) : TryClaimAndMove(from, to);

    private static bool TryClaimAndMove(string from, string to)
    {
        var claim = to + ".new";
        try
        {
            new FileStream(claim, FileMode.CreateNew, FileAccess.Write).Dispose();
        }
        catch (IOException) when (File.Exists(claim) || File.Exists(to))
        {
            return false;
        }

        try
        {
            return TryMoveInOneStep(from, to);
        }
        finally
        {
            File.Delete(claim);
        }
    }

    /// <summary>Moves without overwriting. False when a file has that name; any other failure is thrown.</summary>
    internal static bool TryMoveInOneStep(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(to))
        {
            return false;
        }
    }

    private static Action<Stream> Text(string text) => stream => stream.Write(Encoding.UTF8.GetBytes(text));

    private static void Beside(string path, Action<Stream> write, Action<string> put)
    {
        // A name of its own, so two programs never write into the same one. A short one: the file's own can be as long as a name can be.
        var temporary = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetRandomFileName() + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                write(stream);

                // On the disk before it gets the real name, or a power cut could leave that empty.
                stream.Flush(flushToDisk: true);
            }

            put(temporary);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException && e.Message.Contains(temporary, StringComparison.Ordinal))
        {
            // The tester never chose the temporary name.
            throw Renamed(e, e.Message.Replace(temporary, path, StringComparison.Ordinal));
        }
        finally
        {
            // Gone already when it got its place. When this fails too, the first error is the one to tell.
            Try(() => File.Delete(temporary));
        }
    }

    // The same kind of error, which callers tell apart.
    private static Exception Renamed(Exception e, string message) => e switch
    {
        UnauthorizedAccessException => new UnauthorizedAccessException(message, e),
        DirectoryNotFoundException => new DirectoryNotFoundException(message, e),
        FileNotFoundException => new FileNotFoundException(message, e),
        PathTooLongException => new PathTooLongException(message, e),
        _ => new IOException(message, e.HResult),
    };
}
