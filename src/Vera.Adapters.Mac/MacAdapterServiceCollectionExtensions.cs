using Microsoft.Extensions.DependencyInjection;

using Vera.Core;
using Vera.Input;

namespace Vera.Adapters.Mac;

public static class MacAdapterServiceCollectionExtensions
{
    /// <summary>
    /// Registers macOS screenshots, mouse and keyboard (<see cref="MacScreen"/>), the running app list and a <see cref="Func{IAppAdapter}"/> that makes a new <see cref="MacAdapter"/> each time.
    /// The caller disposes each adapter; the container never holds one, as with the desktop adapter.
    /// </summary>
    public static IServiceCollection AddVeraMacAdapter(this IServiceCollection services)
    {
        // One instance for both, so clicks are mapped with the latest screenshot.
        services.AddSingleton<MacScreen>();
        services.AddSingleton<IScreen>(sp => sp.GetRequiredService<MacScreen>());
        services.AddSingleton<IScreenshotSource>(sp => sp.GetRequiredService<MacScreen>());
        services.AddSingleton<MacPickedWindows>();
        services.AddSingleton<IRunningAppSource, MacRunningApps>();
        services.AddSingleton<IFrontWindow, MacFrontWindow>();

        // Reads the text in screenshots on this Mac.
        services.AddSingleton<ITextReader, MacTextReader>();

        // Finds the faces, ID cards and codes to cover in them.
        services.AddSingleton<IPictureFinder, MacPictureFinder>();
        services.AddSingleton<Func<IAppAdapter>>(sp =>
        {
            var screen = sp.GetRequiredService<IScreen>();
            var picked = sp.GetRequiredService<MacPickedWindows>();
            return () => new MacAdapter(screen, picked);
        });
        return services;
    }
}
