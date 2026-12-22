using SkiaSharp;

using Vera.Core;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>"Where is X?" sends the picture to the model too: for a model that doesn't run on this computer it is covered like the detector's (#31).</summary>
public sealed class PrivacyCoveringLocatorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IElementLocator _inner = Substitute.For<IElementLocator>();
    private readonly ITextReader _reader = Substitute.For<ITextReader>();
    private LocateQuestion? _seen;

    public PrivacyCoveringLocatorTests()
    {
        _inner.LocateAsync(Arg.Do<LocateQuestion>(q => _seen = q), Arg.Any<CancellationToken>()).Returns(new NotThere("No such button."));
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("ana@example.com", new ScreenRect(20, 40, 150, 16), 1)]);
    }

    [Fact]
    public async Task A_hosted_model_gets_the_covered_picture()
    {
        var answer = await Locator(CoverKinds.Default, _reader).LocateAsync(Question(WhitePng()), Ct);

        using var picture = SKBitmap.Decode(_seen!.ScreenshotPng.ToArray());
        picture.GetPixel(100, 41).ShouldBe(SKColors.Black);
        picture.GetPixel(100, 150).ShouldBe(SKColors.White);
        _seen.WindowTitle.ShouldBe("Shop");
        _seen.What.ShouldBe("the OK button");
        answer.ShouldBeOfType<NotThere>();
    }

    [Fact]
    public async Task The_locator_gets_the_picture_as_it_is_when_nothing_is_ticked()
    {
        var png = WhitePng();

        await Locator(CoverKinds.None, _reader).LocateAsync(Question(png), Ct);

        _seen!.ScreenshotPng.ToArray().ShouldBe(png);
    }

    [Fact]
    public async Task When_text_cant_be_read_nothing_is_sent()
    {
        await Should.ThrowAsync<PrivacyCheckUnavailableException>(() => Locator(CoverKinds.Default, null).LocateAsync(Question(WhitePng()), Ct));

        await _inner.DidNotReceiveWithAnyArgs().LocateAsync(default!, Ct);
    }

    private PrivacyCoveringLocator Locator(CoverKinds kinds, ITextReader? reader) => new(_inner, new PrivacyChoice { Kinds = kinds }, new CoverTools([], reader));

    private static LocateQuestion Question(byte[] png) => new(png, "Shop", "the OK button", LocateCare.MustMatch, [], false);

    private static byte[] WhitePng()
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
