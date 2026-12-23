using SkiaSharp;

using Vera.Core;

namespace Vera.Vision.Tests;

public sealed class GreyedOutTests
{
    private static readonly ScreenRect Area = new(20, 10, 60, 20);

    [Theory]
    [InlineData("#efefef", "#b3b3b3", true)] // a browser's own button that is off
    [InlineData("#f9f9f9", "#a0a0a0", true)] // Windows
    [InlineData("#2b2b2b", "#5c5c5c", true)] // a dark theme
    [InlineData("#efefef", "#101010", false)]
    [InlineData("#ffffff", "#767676", false)]
    [InlineData("#1f6feb", "#ffffff", false)]
    [InlineData("#fca311", "#ffffff", false)] // pale, but coloured: that is how the app paints a button to press
    [InlineData("#ffffff", "#7ab8ff", false)]
    public void Pale_grey_words_look_greyed_out(string behind, string words, bool greyedOut) =>
        GreyedOut.Looks(Picture(behind, words), Area, windowWidth: 200).ShouldBe(greyedOut);

    // Twice as many pixels as the window has units, as on a Retina screen.
    [Fact]
    public void The_area_follows_the_pictures_scale() =>
        GreyedOut.Looks(Picture("#efefef", "#b3b3b3", scale: 2), Area, windowWidth: 200).ShouldBe(true);

    [Fact]
    public void Nothing_to_read_says_nothing()
    {
        GreyedOut.Looks(Images.Png(200, 100), Area, 200).ShouldBeNull();
        GreyedOut.Looks(Images.Png(200, 100), new ScreenRect(500, 500, 10, 10), 200).ShouldBeNull();
        GreyedOut.Looks(Images.Png(200, 100), Area, 0).ShouldBeNull();
        GreyedOut.Looks(ReadOnlyMemory<byte>.Empty, Area, 200).ShouldBeNull();
    }

    // Letters as thin upright lines.
    private static byte[] Picture(string behind, string words, int scale = 1)
    {
        using var bitmap = Images.Filled(200 * scale, 100 * scale, SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var back = new SKPaint { Color = SKColor.Parse(behind) };
            using var ink = new SKPaint { Color = SKColor.Parse(words) };
            canvas.Scale(scale);
            canvas.DrawRect(15, 5, 70, 30, back);
            for (var x = 25; x < 75; x += 6)
            {
                canvas.DrawRect(x, 14, 1, 12, ink);
            }
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
