using Microsoft.Extensions.DependencyInjection;

using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Input;
using Vera.Vision.Detection;
using Vera.Vision;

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
        services.AddSingleton<ITextReader>(_ => new SamePictureTextReader(new MacTextReader()));

        // Finds the faces, ID cards and codes to cover in them.
        services.AddSingleton<IPictureFinder>(_ => new SamePictureFinder(new MacPictureFinder()));

        // Records the tester's steps, with the names from the text on the screen in Pure CV. Builds that aren't for Windows also run on Linux, which has no recorder.
        if (OperatingSystem.IsMacOS())
        {
            services.AddSingleton<Func<AppTarget, CancellationToken, IAsyncEnumerable<RecordedAction>>>(sp =>
            {
                var picked = sp.GetRequiredService<MacPickedWindows>();
                var screen = sp.GetRequiredService<IScreen>();
                var reader = sp.GetRequiredService<ITextReader>();
                return (target, ct) => target.Mode == InteractionMode.Vision
                    ? MacStepRecorder.RecordPictureAsync(target, picked, screen, reader, ct)
                    : MacStepRecorder.RecordAsync(target, picked, ct);
            });
        }

        services.AddSingleton<Func<IAppAdapter>>(sp =>
        {
            var screen = sp.GetRequiredService<IScreen>();
            var picked = sp.GetRequiredService<MacPickedWindows>();
            return () => new MacAdapter(screen, picked);
        });
        return services;
    }

    /// <summary>
    /// Registers a <see cref="Func{IElementDetector, IElementLocator, Double, IAppAdapter}"/> that makes a new <see cref="ScreenAdapter"/> (Pure Computer Vision) with the given
    /// detector, locator (or none) and reuse threshold, and one <see cref="VisionReadingCache"/> all of them share, like <c>AddVeraScreenAdapter</c> on Windows.
    /// Needs <see cref="AddVeraMacAdapter"/> first. The caller disposes each adapter.
    /// </summary>
    public static IServiceCollection AddVeraMacScreenAdapter(this IServiceCollection services)
    {
        services.AddSingleton<VisionReadingCache>();
        return services.AddSingleton<Func<IElementDetector, IElementLocator?, double, IAppAdapter>>(sp =>
        {
            var screen = sp.GetRequiredService<IScreen>();
            var cache = sp.GetRequiredService<VisionReadingCache>();
            var picked = sp.GetRequiredService<MacPickedWindows>();
            return (detector, locator, reuseThreshold) => new ScreenAdapter(screen, detector, locator, cache, reuseThreshold, new MacWindowGeometry(picked), TimeProvider.System);
        });
    }
}
