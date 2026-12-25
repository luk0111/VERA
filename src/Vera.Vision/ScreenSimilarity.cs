using SkiaSharp;

using Vera.Core;

namespace Vera.Vision;

/// <summary>Tells whether two screenshots show the same screen, ignoring small changes like a blinking cursor.</summary>
public static class ScreenSimilarity
{
    /// <summary>Largest average brightness difference (0 to 255) in any one part of the picture still counted as the same screen.</summary>
    public const double DefaultThreshold = 2.0;

    private const int Side = 64;

    // 8x8 parts of 8x8 pixels: a small menu or dropdown changes its parts a lot even when the whole picture's average barely moves.
    private const int Cell = 8;

    // Letters cover about a tenth of their box, and a text cursor less than a hundredth of a field.
    private const double SmallChange = 0.05;

    // A pixel counts as changed past this grey difference (0 to 255).
    private const int PixelChange = 16;

    /// <summary>
    /// False when the sizes differ. Otherwise both shrink to 64x64 grey and are split into 8x8 parts;
    /// in every part the average difference must be at most <paramref name="threshold"/>.
    /// A change of only a few pixels, like a caret in a small window, is the same screen even when it moves one part a lot.
    /// </summary>
    public static bool AlmostSame(ReadOnlyMemory<byte> pngA, ReadOnlyMemory<byte> pngB, double threshold)
    {
        using var a = SKBitmap.Decode(pngA.Span);
        using var b = SKBitmap.Decode(pngB.Span);
        if (a is null || b is null || a.Width != b.Width || a.Height != b.Height)
        {
            return false;
        }

        // shortcut: a few hundred pixels at most (a caret at 200% is ~130), so a tiny icon change is missed too; fine for reusing the same elements.
        return PartsAlmostSame(a, b, threshold) || ChangedPixels(a, b) <= Math.Max(150, a.Width * a.Height / 2000);
    }

    /// <summary>
    /// Whether one area looks the same in two pictures of a window. Here every pixel counts, so a tick in a small box is a change;
    /// only a small grey difference in a pixel is ignored. True when there is nothing to compare: other sizes, or an area outside the picture.
    /// </summary>
    /// <param name="area">The area, from the window's top-left corner.</param>
    /// <param name="windowWidth">The window's width; the pictures can be bigger than the window (Retina).</param>
    public static bool SameArea(ReadOnlyMemory<byte> pngA, ReadOnlyMemory<byte> pngB, ScreenRect area, int windowWidth) =>
        ChangedShare(pngA, pngB, area, windowWidth) == 0;

    /// <summary>
    /// Whether something else is in one area of a window now, or its content moved. A text cursor in a field is too small to count.
    /// False when there is nothing to compare.
    /// </summary>
    /// <inheritdoc cref="SameArea" path="/param"/>
    public static bool LooksOther(ReadOnlyMemory<byte> pngA, ReadOnlyMemory<byte> pngB, ScreenRect area, int windowWidth) =>
        ChangedShare(pngA, pngB, area, windowWidth) > SmallChange;

    /// <summary>How much of one area looks different in two pictures of a window, from 0 to 1, counted as in <see cref="SameArea"/>. 0 when there is nothing to compare.</summary>
    /// <inheritdoc cref="SameArea" path="/param"/>
    public static double ChangedShare(ReadOnlyMemory<byte> pngA, ReadOnlyMemory<byte> pngB, ScreenRect area, int windowWidth)
    {
        ArgumentNullException.ThrowIfNull(area);
        using var a = SKBitmap.Decode(pngA.Span);
        using var b = SKBitmap.Decode(pngB.Span);
        if (a is null || b is null || a.Width != b.Width || a.Height != b.Height || windowWidth <= 0)
        {
            return 0;
        }

        var scale = (float)a.Width / windowWidth;
        var pixels = SKRectI.Ceiling(SKRect.Create(area.X * scale, area.Y * scale, area.Width * scale, area.Height * scale), outwards: true);
        if (!pixels.IntersectsWith(a.Info.Rect))
        {
            return 0;
        }

        pixels.Intersect(a.Info.Rect);
        using var partA = new SKBitmap();
        using var partB = new SKBitmap();
        return !a.ExtractSubset(partA, pixels) || !b.ExtractSubset(partB, pixels) ? 0 : (double)ChangedPixels(partA, partB) / (pixels.Width * pixels.Height);
    }

    private static int ChangedPixels(SKBitmap a, SKBitmap b)
    {
        using var ca = a.Copy(SKColorType.Rgba8888);
        using var cb = b.Copy(SKColorType.Rgba8888);
        var pa = ca.GetPixelSpan();
        var pb = cb.GetPixelSpan();
        var changed = 0;
        for (var i = 0; i + 3 < pa.Length; i += 4)
        {
            var ga = (299 * pa[i]) + (587 * pa[i + 1]) + (114 * pa[i + 2]);
            var gb = (299 * pb[i]) + (587 * pb[i + 1]) + (114 * pb[i + 2]);
            if (Math.Abs(ga - gb) > PixelChange * 1000)
            {
                changed++;
            }
        }

        return changed;
    }

    private static bool PartsAlmostSame(SKBitmap a, SKBitmap b, double threshold)
    {
        var small = new SKImageInfo(Side, Side, SKColorType.Rgba8888, SKAlphaType.Premul);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        using var sa = a.Resize(small, sampling);
        using var sb = b.Resize(small, sampling);

        for (var cy = 0; cy < Side; cy += Cell)
        {
            for (var cx = 0; cx < Side; cx += Cell)
            {
                double total = 0;
                for (var y = cy; y < cy + Cell; y++)
                {
                    for (var x = cx; x < cx + Cell; x++)
                    {
                        total += Math.Abs(Grey(sa.GetPixel(x, y)) - Grey(sb.GetPixel(x, y)));
                    }
                }

                if (total / (Cell * Cell) > threshold)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static double Grey(SKColor c) => (0.299 * c.Red) + (0.587 * c.Green) + (0.114 * c.Blue);
}
