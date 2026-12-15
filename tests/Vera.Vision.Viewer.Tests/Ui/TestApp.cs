using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;

using Vera.Vision.Viewer.Themes;

namespace Vera.Vision.Viewer.Tests.Ui;

/// <summary>A window-less app with the Lab's theme, drawn with Skia so tests can take real screenshots.</summary>
public sealed class TestApp : Avalonia.Application
{
    public override void Initialize() => Styles.Add(new VisionTheme());

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}


/// <summary>Runs test code on the one headless UI thread. UI tests share the app (and its theme), so they run one at a time.</summary>
internal static class Ui
{
    public const string Collection = "UI";

    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() => HeadlessUnitTestSession.StartNew(typeof(TestApp)));

    public static void Run(Action action) => Session.Value.Dispatch(action, CancellationToken.None).GetAwaiter().GetResult();
}

[CollectionDefinition(Ui.Collection, DisableParallelization = true)]
public sealed class UiTests;
