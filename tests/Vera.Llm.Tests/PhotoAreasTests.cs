using SkiaSharp;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>Areas of a screenshot that look like a photo: many colours, or colours that change smoothly (#31).</summary>
public sealed class PhotoAreasTests
{
    [Fact]
    public void A_flat_screen_has_no_photo() => PhotoAreas.Find(Screen(_ => { }), []).ShouldBeEmpty();

    [Fact]
    public void A_photo_block_is_found()
    {
        var area = PhotoAreas.Find(Screen(canvas => Noise(canvas, 200, 100, 120, 120)), []).ShouldHaveSingleItem();

        area.X.ShouldBeInRange(184, 200);
        area.Y.ShouldBeInRange(84, 100);
        (area.X + area.Width).ShouldBeInRange(320, 336);
        (area.Y + area.Height).ShouldBeInRange(220, 236);
    }

    [Theory]
    [InlineData(40, 200)]
    [InlineData(44, 204)]
    [InlineData(48, 208)]
    public void A_small_icon_is_not_a_photo(int x, int y) => PhotoAreas.Find(Screen(canvas => Noise(canvas, x, y, 24, 24)), []).ShouldBeEmpty();

    [Fact]
    public void Two_photos_are_two_areas() =>
        PhotoAreas.Find(Screen(canvas =>
        {
            Noise(canvas, 20, 160, 80, 80);
            Noise(canvas, 240, 160, 80, 80);
        }), []).Count.ShouldBe(2);

    // A sky, or a blurred background: few colours in one place, but never two pixels the same for long.
    [Theory]
    [InlineData(0, 100)]
    [InlineData(150, 0)]
    [InlineData(150, 100)]
    public void A_gradient_counts_as_a_photo(int toX, int toY)
    {
        var area = PhotoAreas.Find(Screen(canvas =>
        {
            using var shader = SKShader.CreateLinearGradient(new SKPoint(200, 100), new SKPoint(200 + toX, 100 + toY), [SKColors.DarkBlue, SKColors.Orange], SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            canvas.DrawRect(200, 100, 150, 100, paint);
        }), []).ShouldHaveSingleItem();

        area.X.ShouldBeInRange(184, 203);
        area.Y.ShouldBeInRange(84, 103);
        (area.X + area.Width).ShouldBeInRange(347, 366);
        (area.Y + area.Height).ShouldBeInRange(197, 216);
    }

    // Letters smoothed in colour (as Windows draws them) have many colours too.
    [Fact]
    public void Text_lines_are_not_photos() =>
        PhotoAreas.Find(Screen(canvas => Noise(canvas, 100, 120, 200, 60)), [new ScreenRect(100, 120, 200, 60)]).ShouldBeEmpty();

    // Grey, with white buttons and black text.
    private static byte[] Screen(Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(400, 300);
        using (var canvas = new SKCanvas(bitmap))
        using (var white = new SKPaint { Color = SKColors.White })
        using (var black = new SKPaint { Color = SKColors.Black, IsAntialias = true })
        using (var font = new SKFont { Size = 14 })
        {
            canvas.Clear(new SKColor(230, 230, 230));
            for (var i = 0; i < 3; i++)
            {
                canvas.DrawRect(10 + (i * 120), 10, 100, 30, white);
                canvas.DrawText("Open the file", 14 + (i * 120), 30, SKTextAlign.Left, font, black);
                canvas.DrawText("Some longer text under the buttons, on its own line", 10, 60 + (i * 16), SKTextAlign.Left, font, black);
            }

            draw(canvas);
        }

        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    internal static void Noise(SKCanvas canvas, int x, int y, int width, int height)
    {
        var random = new Random(7);
        using var paint = new SKPaint();
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                paint.Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                canvas.DrawRect(x + column, y + row, 1, 1, paint);
            }
        }
    }
}
