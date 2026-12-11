using SkiaSharp;

namespace Vera.Vision;

/// <summary>Tells whether two screenshots show the same screen, ignoring small changes like a blinking cursor.</summary>
public static class ScreenSimilarity
{
    /// <summary>Largest average brightness difference (0 to 255) still counted as the same screen.</summary>
    public const double DefaultThreshold = 2.0;

    private const int Side = 64;

    /// <summary>False when the sizes differ. Otherwise both shrink to 64x64 grey and the average difference must be at most <paramref name="threshold"/>.</summary>
    public static bool AlmostSame(ReadOnlyMemory<byte> pngA, ReadOnlyMemory<byte> pngB, double threshold)
    {
        using var a = SKBitmap.Decode(pngA.Span);
        using var b = SKBitmap.Decode(pngB.Span);
        if (a is null || b is null || a.Width != b.Width || a.Height != b.Height)
        {
            return false;
        }

        var small = new SKImageInfo(Side, Side, SKColorType.Rgba8888, SKAlphaType.Premul);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        using var sa = a.Resize(small, sampling);
        using var sb = b.Resize(small, sampling);

        double total = 0;
        for (var y = 0; y < Side; y++)
        {
            for (var x = 0; x < Side; x++)
            {
                total += Math.Abs(Grey(sa.GetPixel(x, y)) - Grey(sb.GetPixel(x, y)));
            }
        }

        return total / (Side * Side) <= threshold;
    }

    private static double Grey(SKColor c) => (0.299 * c.Red) + (0.587 * c.Green) + (0.114 * c.Blue);
}
