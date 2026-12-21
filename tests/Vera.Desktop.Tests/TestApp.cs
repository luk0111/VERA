using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;

namespace Vera.Desktop.Tests;

/// <summary>The real app's styles without a real window, drawn with Skia so tests can take pictures. Menus are windows of their own, as on a real screen.</summary>
public sealed class TestApp : App
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false, OverlayPopups = false });
}

/// <summary>Runs test code on the one headless UI thread, one test at a time.</summary>
internal static class Ui
{
    public const string Collection = "UI";

    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static Task RunAsync(Func<Task> action) => Session.Value.Dispatch(
        async () =>
        {
            await action();
            return true;
        },
        CancellationToken.None);
}

[CollectionDefinition(Ui.Collection, DisableParallelization = true)]
public sealed class UiTests;
