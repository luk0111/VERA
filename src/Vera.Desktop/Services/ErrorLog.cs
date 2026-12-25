using System.Globalization;

namespace Vera.Desktop.Services;

/// <summary>Errors nobody expected, for whoever looks into them. Stays on this computer.</summary>
internal static class ErrorLog
{
    /// <summary><c>errors.log</c> next to the tester's settings.</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VERA", "errors.log");

    /// <summary>Best effort: a full disk must not make things worse.</summary>
    public static void Write(string path, Exception error)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, string.Create(CultureInfo.InvariantCulture, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {error}\n\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
