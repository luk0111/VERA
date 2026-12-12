using SkiaSharp;

using Vera.Core;

namespace Vera.Adapters.Desktop.Tests;

public sealed class WindowsTextReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Text_in_a_picture_is_read_with_its_position()
    {
        var lines = await new WindowsTextReader().ReadAsync(Picture(800, 400, ("Wrong password", 40, 80), ("Log in", 600, 330)), Ct);

        var error = lines.Single(l => l.Text.Contains("Wrong password", StringComparison.OrdinalIgnoreCase));
        error.Bounds.Y.ShouldBeLessThan(150);
        var login = lines.Single(l => l.Text.Contains("Log in", StringComparison.OrdinalIgnoreCase));
        login.Bounds.X.ShouldBeGreaterThan(500);
        login.Bounds.Y.ShouldBeGreaterThan(250);
        lines[0].ShouldBe(error);   // top to bottom
    }

    [Fact]
    public async Task A_picture_without_text_gives_no_lines()
    {
        (await new WindowsTextReader().ReadAsync(Picture(300, 200), Ct)).ShouldBeEmpty();
    }

    private static byte[] Picture(int width, int height, params (string Text, float X, float Y)[] texts)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var font = new SKFont { Size = 28 };
        foreach (var (text, x, y) in texts)
        {
            surface.Canvas.DrawText(text, x, y, SKTextAlign.Left, font, paint);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
