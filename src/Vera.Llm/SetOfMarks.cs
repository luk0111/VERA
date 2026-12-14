using SkiaSharp;

using Vera.Core;
using Vera.Vision;

namespace Vera.Llm;

/// <summary>
/// Draws each element's number on a copy of the screenshot (Set-of-Marks), so the model can answer with a number.
/// Part of what the model sees; the screenshot in <see cref="ScreenState"/> itself stays unmarked.
/// Always drawn last, after the image steps (<see cref="ModelImage"/>), and not one of them: without the numbers the model can't answer.
/// </summary>
internal static class SetOfMarks
{
    private static readonly SKColor MarkColor = new(255, 0, 170);

    /// <summary>Marks the screenshot as it is, without any image steps.</summary>
    /// <param name="elements">Element 0 is the window: its bounds are the screenshot's area. The others are marked.</param>
    public static byte[] Draw(ReadOnlyMemory<byte> png, IReadOnlyList<UiElement> elements)
    {
        using var image = SKBitmap.Decode(png.ToArray());
        return Draw(image, elements, PixelMap.Identity);
    }

    /// <summary>Marks an image the chain made from the screenshot.</summary>
    /// <param name="image">The chain's last image. Not changed.</param>
    /// <param name="elements">Element 0 is the window: its bounds are the screenshot's area. The others are marked.</param>
    /// <param name="map">From the screenshot to <paramref name="image"/>, so each mark lands on its element.</param>
    public static byte[] Draw(SKBitmap image, IReadOnlyList<UiElement> elements, PixelMap map)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(map);
        CheckWindowFirst(elements);

        using var surface = SKSurface.Create(new SKImageInfo(image.Width, image.Height));
        var canvas = surface.Canvas;
        using (var source = SKImage.FromBitmap(image))
        {
            canvas.DrawImage(source, 0, 0, SKSamplingOptions.Default);
        }

        // Marks are drawn in screenshot pixels and shrink with the image, as they did before the chain (#104),
        // so with the default chain the model gets the same picture.
        var total = map.Total;
        canvas.Scale((float)total.ScaleX, (float)total.ScaleY);
        canvas.Translate((float)-total.OffsetX, (float)-total.OffsetY);

        // With many marks (a big page for Gemini, #41) labels and outlines get smaller, so they don't cover each other and the buttons.
        var (fontSize, strokeWidth) = MarkSize(elements.Count - 1);
        using var outline = new SKPaint { Color = MarkColor, Style = SKPaintStyle.Stroke, StrokeWidth = strokeWidth, IsAntialias = false };
        using var label = new SKPaint { Color = MarkColor, Style = SKPaintStyle.Fill };
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var font = new SKFont { Size = fontSize };

        var window = elements[0].Bounds;
        foreach (var element in elements.Skip(1))
        {
            var x = element.Bounds.X - window.X;
            var y = element.Bounds.Y - window.Y;
            canvas.DrawRect(x, y, element.Bounds.Width, element.Bounds.Height, outline);

            var number = element.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var width = font.MeasureText(number) + 6;
            canvas.DrawRect(x, y, width, font.Size + 3, label);
            canvas.DrawText(number, x + 3, y + font.Size, SKTextAlign.Left, font, text);
        }

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    internal static void CheckWindowFirst(IReadOnlyList<UiElement> elements)
    {
        if (elements.Count == 0 || elements[0].Role != "Window")
        {
            throw new ArgumentException("The first element must be the window.", nameof(elements));
        }
    }

    /// <summary>Label size and outline width for <paramref name="marks"/> numbers: the usual size up to 80, then smaller.</summary>
    internal static (float FontSize, float StrokeWidth) MarkSize(int marks) => marks switch
    {
        <= 80 => (14, 2),
        <= 160 => (11, 1),
        _ => (9, 1),
    };
}
