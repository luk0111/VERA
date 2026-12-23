namespace Vera.Desktop.Tests;

/// <summary>Holds a file of the saved tests: it can be read but not deleted until this is disposed.</summary>
internal sealed class Holding : IDisposable
{
    private readonly string _folder;
    private readonly FileStream? _open;
    private readonly bool _holds;

    private Holding(string folder, string id)
    {
        _folder = folder;
        if (OperatingSystem.IsWindows())
        {
            _open = new FileStream(Path.Combine(folder, id + ".json"), FileMode.Open, FileAccess.Read, FileShare.Read);
            _holds = true;
            return;
        }

        // There a file that is open can be deleted, but not from a folder that can't be written to.
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        _holds = !CanWrite();
        if (!_holds)
        {
            Dispose();
        }
    }

    /// <summary>Skips the test where that can't be done.</summary>
    public static Holding Of(string folder, string id)
    {
        var holding = new Holding(folder, id);
        Assert.SkipUnless(holding._holds, "This user may delete any file, e.g. root in a container.");
        return holding;
    }

    public void Dispose()
    {
        _open?.Dispose();
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private bool CanWrite()
    {
        try
        {
            var file = Path.Combine(_folder, "probe");
            File.WriteAllText(file, "");
            File.Delete(file);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
