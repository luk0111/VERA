using Avalonia;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Vera.Application;
using Vera.Desktop.Services;

namespace Vera.Desktop;

/// <summary>VERA in a window (#40). Usage: <c>dotnet run --project src/Vera.Desktop</c>. The terminal app (<c>src/Vera.Cli</c>) uses the same settings and runs.</summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VERA");
        var work = WorkFolder.Choose(Environment.CurrentDirectory, AppContext.BaseDirectory, own);
        Directory.CreateDirectory(work);
        Directory.SetCurrentDirectory(work);

        using var settings = new UserSettingsStore(UserSettingsStore.DefaultPath);
        using var services = Start(settings);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Also used by the Avalonia previewer in the IDE.
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();

    private static ServiceProvider? Start(UserSettingsStore settings)
    {
        try
        {
            var config = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false)
                // Each tester's own overrides. Ignored by git.
                .AddJsonFile("appsettings.Local.json", optional: true)
                .Build();
            var parts = new ServiceCollection().AddVeraApplication(config);
            FloatingScreen.AddTo(parts);
            var services = parts.BuildServiceProvider();

            // Before there is a window thread, so waiting here can't block one.
            App.Vera = VeraService.StartAsync(services, settings).GetAwaiter().GetResult();
            return services;
        }
        catch (Exception e) when (e is VeraConfigurationException or FileNotFoundException or InvalidDataException)
        {
            App.StartProblem = $"{e.Message} {(e as InvalidDataException)?.InnerException?.Message}".TrimEnd();
            return null;
        }
    }
}
