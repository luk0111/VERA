using Microsoft.Extensions.DependencyInjection;

using Vera.Core;
using Vera.Input;
using Vera.Vision.Detection;
using Vera.Vision;

namespace Vera.Adapters.Desktop;

public static class DesktopAdapterServiceCollectionExtensions
{
    /// <summary>
    /// Registers a <see cref="Func{IAppAdapter}"/> that makes a new <see cref="DesktopAdapter"/> each time. Needs an <see cref="IScreen"/> registered (<c>AddVeraInput</c> does it).
    /// The caller disposes each adapter; the container never holds one, since it can't dispose an only-async-disposable service when disposed synchronously.
    /// </summary>
    public static IServiceCollection AddVeraDesktopAdapter(this IServiceCollection services)
    {
        // Reads the text in screenshots on this PC.
        services.AddSingleton<ITextReader>(_ => new SamePictureTextReader(new WindowsTextReader()));

        // Finds the faces to cover in them.
        services.AddSingleton<IPictureFinder>(_ => new SamePictureFinder(new WindowsPictureFinder()));

        // Records the tester's steps, with the names from the text on the screen in Pure CV (#160).
        services.AddSingleton<Func<AppTarget, CancellationToken, IAsyncEnumerable<RecordedAction>>>(sp =>
        {
            var screen = sp.GetRequiredService<IScreen>();
            var reader = sp.GetRequiredService<ITextReader>();
            return (target, ct) => target.Mode == InteractionMode.Vision
                ? StepRecorder.RecordPictureAsync(target, screen, reader, ct)
                : StepRecorder.RecordAsync(target, ct);
        });
        return services.AddSingleton<Func<IAppAdapter>>(sp =>
        {
            var screen = sp.GetRequiredService<IScreen>();
            return () => new DesktopAdapter(screen);
        });
    }

    /// <summary>
    /// Registers a <see cref="Func{IElementDetector, IElementLocator, Double, IAppAdapter}"/> that makes a new <see cref="ScreenAdapter"/> with the given detector, locator (or none) and reuse threshold,
    /// and one <see cref="VisionReadingCache"/> all of them share. Needs an <see cref="IScreen"/> registered. The caller disposes each adapter.
    /// </summary>
    public static IServiceCollection AddVeraScreenAdapter(this IServiceCollection services)
    {
        services.AddSingleton<VisionReadingCache>();
        return services.AddSingleton<Func<IElementDetector, IElementLocator?, double, IAppAdapter>>(sp =>
        {
            var screen = sp.GetRequiredService<IScreen>();
            var cache = sp.GetRequiredService<VisionReadingCache>();
            return (detector, locator, reuseThreshold) => new ScreenAdapter(screen, detector, locator, cache, reuseThreshold);
        });
    }
}
