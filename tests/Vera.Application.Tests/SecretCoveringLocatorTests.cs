using SkiaSharp;

using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class SecretCoveringLocatorTests
{
    private const int App = 42;

    private static readonly ScreenRect Window = new(100, 100, 400, 300);
    private static readonly UiElement Password = new(1, "Edit", "Password", new ScreenRect(110, 110, 200, 20), true, "pw", "");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_locator_gets_the_picture_with_the_secret_field_painted_over()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"], Window);
        var inner = new FakeLocator();

        var answer = await new SecretCoveringLocator(inner, trail, App).LocateAsync(Question(WhitePng(), "Shop"), Ct);

        using var seen = SKBitmap.Decode(inner.Seen!.ScreenshotPng.ToArray());
        seen.GetPixel(20, 20).ShouldBe(SKColors.Black);
        seen.GetPixel(20, 60).ShouldBe(SKColors.White);
        answer.ShouldBeOfType<Picked>().Number.ShouldBe(1);
    }

    [Fact]
    public async Task The_locator_gets_the_window_title_with_the_secret_masked()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"], Window);
        var inner = new FakeLocator();

        await new SecretCoveringLocator(inner, trail, App).LocateAsync(Question(WhitePng(), "Welcome s3cret"), Ct);

        inner.Seen!.WindowTitle.ShouldBe("Welcome ***");
        inner.Seen.What.ShouldBe("the Save button");
    }

    [Fact]
    public async Task Another_apps_picture_is_sent_as_it_is()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"], Window);
        var inner = new FakeLocator();
        var png = WhitePng();

        await new SecretCoveringLocator(inner, trail, App + 1).LocateAsync(Question(png, "Shop"), Ct);

        inner.Seen!.ScreenshotPng.ToArray().ShouldBe(png);
    }

    private static LocateQuestion Question(byte[] png, string title) => new(png, title, "the Save button", LocateCare.Act, [], false);

    private static byte[] WhitePng()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Window.Width, Window.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class FakeLocator : IElementLocator
    {
        public LocateQuestion? Seen { get; private set; }

        public Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct)
        {
            Seen = question;
            return Task.FromResult<LocateAnswer>(new Picked(1, "It says Save."));
        }
    }
}
