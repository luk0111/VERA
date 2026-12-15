using SkiaSharp;

using Vera.Core;

namespace Vera.Adapters.Mac.Tests;

public sealed class MacPictureFinderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_flat_picture_has_nothing()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");

        (await new MacPictureFinder().FindAsync(Picture(400, 300, canvas => canvas.Clear(SKColors.LightGray)), Ct)).ShouldBeEmpty();
    }

    // "VERA" in Code 39. Its box must cover the whole height of the bars: Vision can give only a line through them.
    [Fact]
    public async Task A_barcode_is_found_whole()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");

        var found = await new MacPictureFinder().FindAsync(Picture(800, 500, canvas => Code39(canvas, "*VERA*", 150, 200, 100)), Ct);

        var code = found.Where(f => f.Kind == PictureKind.Code).ShouldHaveSingleItem().Bounds;
        code.X.ShouldBeInRange(120, 165);
        code.Y.ShouldBeLessThanOrEqualTo(205);
        (code.Y + code.Height).ShouldBeGreaterThanOrEqualTo(295);
    }

    // An app's window has white panels on grey, like papers on a table. Covering one would hide the app.
    [Fact]
    public async Task A_panel_of_the_app_is_not_a_document()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");

        var found = await new MacPictureFinder().FindAsync(
            Picture(1200, 800, canvas =>
            {
                using var white = new SKPaint { Color = SKColors.White };
                using var black = new SKPaint { Color = SKColors.Black, IsAntialias = true };
                using var font = new SKFont { Size = 18 };
                canvas.Clear(new SKColor(225, 225, 230));
                canvas.DrawRect(300, 60, 860, 700, white);
                for (var i = 0; i < 12; i++)
                {
                    canvas.DrawText($"Menu item {i}", 30, 90 + (i * 40), SKTextAlign.Left, font, black);
                    canvas.DrawText($"Row {i} of the list, with some words about the order", 330, 110 + (i * 50), SKTextAlign.Left, font, black);
                }
            }), Ct);

        found.ShouldBeEmpty();
    }

    // The same window, 1200x800: its panel, and an ID card shown on it.
    [Theory]
    [InlineData(500, 250, 430, 270, true)]     // an ID card
    [InlineData(500, 250, 400, 282, true)]     // a passport page
    [InlineData(300, 60, 860, 560, false)]     // the panel, with a face somewhere in it
    [InlineData(500, 250, 430, 242, false)]    // a video
    [InlineData(500, 250, 300, 300, false)]    // a profile tile
    public void A_document_is_a_rectangle_shaped_like_a_card_with_a_face_in_it(int x, int y, int width, int height, bool isDocument) =>
        MacPictureFinder.Cards([new ScreenRect(x, y, width, height)], [new ScreenRect(530, 320, 80, 90)], 1200, 800).Count.ShouldBe(isDocument ? 1 : 0);

    [Fact]
    public void A_card_without_a_face_is_part_of_the_app()
    {
        MacPictureFinder.Cards([new ScreenRect(500, 250, 430, 270)], [], 1200, 800).ShouldBeEmpty();
        MacPictureFinder.Cards([new ScreenRect(500, 250, 430, 270)], [new ScreenRect(50, 50, 80, 90)], 1200, 800).ShouldBeEmpty();
    }

    private static void Code39(SKCanvas canvas, string text, int x, int y, int height)
    {
        // Bars and gaps in turn, w = wide.
        var patterns = new Dictionary<char, string>
        {
            ['*'] = "nwnnwnwnn", ['V'] = "nwwnnnnnw", ['E'] = "wnnnwwnnn", ['R'] = "wnnnnnwwn", ['A'] = "wnnnnwnnw",
        };
        using var black = new SKPaint { Color = SKColors.Black };
        foreach (var letter in text)
        {
            for (var i = 0; i < 9; i++)
            {
                var width = patterns[letter][i] == 'w' ? 9 : 3;
                if (i % 2 == 0)
                {
                    canvas.DrawRect(x, y, width, height, black);
                }

                x += width;
            }

            x += 3;
        }
    }

    private static byte[] Picture(int width, int height, Action<SKCanvas> draw)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.White);
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
