namespace Vera.Application;

internal static class WholeFile
{
    // Written beside it first, so a full disk or a shutdown never leaves half a file.
    public static void Write(string path, string text)
    {
        var beside = path + ".tmp";
        File.WriteAllText(beside, text);
        File.Move(beside, path, overwrite: true);
    }
}
