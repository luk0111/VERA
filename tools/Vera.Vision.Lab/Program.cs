using Avalonia;

namespace Vera.Vision.Lab;

/// <summary>
/// Shows the frames VERA saves: the image after each step, and the boundaries on it (#104).
/// Usage: <c>dotnet run --project tools/Vera.Vision.Lab [folder]</c>; the folder defaults to <c>runs/vision</c> under the current folder.
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Also used by the Avalonia previewer in the IDE.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
