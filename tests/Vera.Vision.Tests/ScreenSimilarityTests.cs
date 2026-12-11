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
    public void A_blinking_cursor_in_a_small_dialog_is_almost_same()
    {
        // 150% scaling: a 2x24 caret is most of one part's change in a 360x240 login dialog.
        using var bitmap = Images.Filled(360, 240, SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.Black })
        {
            canvas.DrawRect(100, 100, 2, 24, paint);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        ScreenSimilarity.AlmostSame(Images.Png(360, 240), data.ToArray(), ScreenSimilarity.DefaultThreshold).ShouldBeTrue();
    }

    [Fact]
    public void A_small_menu_in_a_small_dialog_is_not_the_same()
    {
        using var bitmap = Images.Filled(360, 240, SKColors.White);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = new SKColor(230, 230, 230) })
        {
            canvas.DrawRect(20, 30, 80, 60, paint);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        ScreenSimilarity.AlmostSame(Images.Png(360, 240), data.ToArray(), ScreenSimilarity.DefaultThreshold).ShouldBeFalse();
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
    public void A_small_dropdown_is_not_the_same()
    {
        using var bitmap = Images.Filled(800, 600, SKColors.White);

        // A light menu on a white window: over the whole picture the change is only about 1 grey level on average.
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = new SKColor(230, 230, 230) })
        {
            canvas.DrawRect(100, 80, 120, 160, paint);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        ScreenSimilarity.AlmostSame(Images.Png(800, 600), data.ToArray(), ScreenSimilarity.DefaultThreshold).ShouldBeFalse();
    }

    [Fact]
    public void Different_sizes_are_not_the_same() =>
        ScreenSimilarity.AlmostSame(Images.Png(800, 600), Images.Png(801, 600), ScreenSimilarity.DefaultThreshold).ShouldBeFalse();
}
