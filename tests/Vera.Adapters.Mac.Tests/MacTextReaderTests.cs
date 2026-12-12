using SkiaSharp;

using Vera.Core;

namespace Vera.Adapters.Mac.Tests;

public sealed class MacTextReaderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Text_in_a_picture_is_read_with_its_position()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");
        var png = Picture(800, 400, ("Your verification code is 482913", 40, 80), ("Log in", 600, 330));

        var lines = await new MacTextReader().ReadAsync(png, Ct);

        var code = lines.Single(l => l.Text.Contains("482913", StringComparison.Ordinal));
        code.Text.ShouldContain("verification code");
        code.Bounds.Y.ShouldBeLessThan(150);   // near the top, where it was drawn
        var login = lines.Single(l => l.Text.Contains("Log in", StringComparison.Ordinal));
        login.Bounds.X.ShouldBeGreaterThan(500);   // on the right
        login.Bounds.Y.ShouldBeGreaterThan(250);   // near the bottom
    }

    // #31: a picture covers one private word, so each word's place is read too.
    [Fact]
    public async Task Each_word_is_read_with_its_own_position()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");
        var png = Picture(900, 200, ("Contul de iban 347828428 fa fii emis", 40, 100));

        var line = (await new MacTextReader().ReadAsync(png, Ct)).ShouldHaveSingleItem();

        var words = line.Words.ShouldNotBeNull();
        words.Select(w => line.Text.Substring(w.Start, w.Length)).ShouldBe(line.Text.Split(' '));
        var iban = words.Single(w => line.Text.Substring(w.Start, w.Length) == "iban").Bounds;
        var number = words.Single(w => line.Text.Substring(w.Start, w.Length) == "347828428").Bounds;
        number.X.ShouldBeGreaterThanOrEqualTo(iban.X + iban.Width);
        number.Width.ShouldBeLessThan(line.Bounds.Width / 2);
        number.Y.ShouldBeInRange(line.Bounds.Y - 5, line.Bounds.Y + 5);
    }

    [Fact]
    public async Task A_picture_without_text_gives_no_lines()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");

        var lines = await new MacTextReader().ReadAsync(Picture(300, 200), Ct);

        lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task Romanian_letters_are_read()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Apple Vision only exists on macOS.");

        var lines = await new MacTextReader().ReadAsync(Picture(900, 200, ("Parolă greșită. Încearcă din nou.", 40, 100)), Ct);

        lines.ShouldHaveSingleItem().Text.ShouldBe("Parolă greșită. Încearcă din nou.");
    }

    [Fact]
    public void Visions_bottom_left_fractions_become_top_left_pixels()
    {
        // A box at the bottom-left quarter of a 1000x800 picture.
        MacTextReader.ToPixels(0, 0, 0.5, 0.25, 1000, 800).ShouldBe(new ScreenRect(0, 600, 500, 200));

        // A box at the very top.
        MacTextReader.ToPixels(0.1, 0.9, 0.2, 0.1, 1000, 800).ShouldBe(new ScreenRect(100, 0, 200, 80));
    }

    [Fact]
    public void The_size_is_read_from_the_png_header()
    {
        MacTextReader.PngSize(Picture(321, 123)).ShouldBe((321, 123));
    }

    [Fact]
    public void Bytes_that_are_not_a_png_are_refused()
    {
        Should.Throw<ArgumentException>(() => MacTextReader.PngSize(new byte[30]));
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
