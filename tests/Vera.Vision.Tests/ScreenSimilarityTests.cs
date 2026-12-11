using SkiaSharp;

namespace Vera.Vision.Tests;

public sealed class ScreenSimilarityTests
{
    [Fact]
    public void The_same_png_is_almost_same()
    {
        var png = Images.Png(800, 600);

        ScreenSimilarity.AlmostSame(png, png, ScreenSimilarity.DefaultThreshold).ShouldBeTrue();
    }

    [Fact]
    public void A_blinking_cursor_is_almost_same()
    {
        using var bitmap = Images.Filled(800, 600, SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.Black })
        {
            canvas.DrawRect(400, 300, 2, 16, paint);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        ScreenSimilarity.AlmostSame(Images.Png(800, 600), data.ToArray(), ScreenSimilarity.DefaultThreshold).ShouldBeTrue();
    }

    [Fact]
    public void A_new_dialog_is_not_the_same()
    {
        using var bitmap = Images.Filled(800, 600, SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.Gray })
        {
            canvas.DrawRect(250, 200, 300, 200, paint);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        ScreenSimilarity.AlmostSame(Images.Png(800, 600), data.ToArray(), ScreenSimilarity.DefaultThreshold).ShouldBeFalse();
    }

    [Fact]
    public void Different_sizes_are_not_the_same() =>
        ScreenSimilarity.AlmostSame(Images.Png(800, 600), Images.Png(801, 600), ScreenSimilarity.DefaultThreshold).ShouldBeFalse();
}
