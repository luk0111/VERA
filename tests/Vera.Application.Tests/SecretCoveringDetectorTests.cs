using SkiaSharp;

using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class SecretCoveringDetectorTests
{
    private const int App = 42;

    private static readonly ScreenRect Window = new(100, 100, 400, 300);
    private static readonly UiElement Password = new(1, "Edit", "Password", new ScreenRect(110, 110, 200, 20), true, "pw", "");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_detector_gets_the_picture_with_the_secret_field_painted_over()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"], Window);
        var inner = new FakeDetector();

        await new SecretCoveringDetector(inner, trail, App).DetectAsync(WhitePng(), "Shop", Ct);

        using var seen = SKBitmap.Decode(inner.Seen);
        seen.GetPixel(20, 20).ShouldBe(SKColors.Black);
        seen.GetPixel(20, 60).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task Another_apps_picture_is_sent_as_it_is()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"], Window);
        var inner = new FakeDetector();
        var png = WhitePng();

        await new SecretCoveringDetector(inner, trail, App + 1).DetectAsync(png, "Shop", Ct);

        inner.Seen.ShouldBe(png);
    }

    [Fact]
    public async Task The_detector_gets_the_window_title_with_the_secret_masked()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"], Window);
        var inner = new FakeDetector();

        await new SecretCoveringDetector(inner, trail, App).DetectAsync(WhitePng(), "Welcome s3cret", Ct);

        inner.Title.ShouldBe("Welcome ***");
    }

    private static byte[] WhitePng()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Window.Width, Window.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class FakeDetector : IElementDetector
    {
        public byte[] Seen { get; private set; } = [];

        public string Title { get; private set; } = "";

        public Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
        {
            Seen = screenshotPng.ToArray();
            Title = windowTitle;
            return Task.FromResult<IReadOnlyList<DetectedElement>>([]);
        }
    }
}
