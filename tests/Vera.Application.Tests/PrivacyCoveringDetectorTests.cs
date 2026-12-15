using SkiaSharp;

using Vera.Core;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>Computer vision sends a picture to find the buttons, before anything else is known about the screen: it is covered too (#31).</summary>
public sealed class PrivacyCoveringDetectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly IElementDetector _inner = Substitute.For<IElementDetector>();
    private readonly ITextReader _reader = Substitute.For<ITextReader>();
    private byte[]? _seen;

    public PrivacyCoveringDetectorTests()
    {
        _inner.DetectAsync(Arg.Do<ReadOnlyMemory<byte>>(png => _seen = png.ToArray()), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns([new DetectedElement("Button", "OK", new ScreenRect(1, 2, 3, 4))]);
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("ana@example.com", new ScreenRect(20, 40, 150, 16), 1)]);
    }

    [Fact]
    public async Task The_detector_gets_the_covered_picture()
    {
        var found = await Detector(CoverKinds.Default, _reader).DetectAsync(WhitePng(), "Shop", Ct);

        using var picture = SKBitmap.Decode(_seen);
        picture.GetPixel(100, 41).ShouldBe(SKColors.Black);
        picture.GetPixel(100, 150).ShouldBe(SKColors.White);
        found.ShouldHaveSingleItem().Name.ShouldBe("OK");
        await _inner.Received(1).DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), "Shop", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_detector_gets_the_picture_as_it_is_when_nothing_is_ticked()
    {
        var png = WhitePng();

        await Detector(CoverKinds.None, _reader).DetectAsync(png, "Shop", Ct);

        _seen.ShouldBe(png);
    }

    // The tester can change the ticks while a chat is open: the detector made for it must follow.
    [Fact]
    public async Task A_choice_changed_later_counts()
    {
        var choice = new PrivacyChoice { Kinds = CoverKinds.None };
        var detector = new PrivacyCoveringDetector(_inner, choice, new CoverTools([], _reader));
        choice.Kinds = CoverKinds.PrivateText;

        await detector.DetectAsync(WhitePng(), "Shop", Ct);

        using var picture = SKBitmap.Decode(_seen);
        picture.GetPixel(100, 41).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task A_picture_that_cant_be_read_isnt_sent()
    {
        await Should.ThrowAsync<PrivacyCheckUnavailableException>(() => Detector(CoverKinds.Default, null).DetectAsync(WhitePng(), "Shop", Ct));

        await _inner.DidNotReceiveWithAnyArgs().DetectAsync(default, default!, Ct);
    }

    private PrivacyCoveringDetector Detector(CoverKinds kinds, ITextReader? reader) => new(_inner, new PrivacyChoice { Kinds = kinds }, new CoverTools([], reader));

    private static byte[] WhitePng()
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
