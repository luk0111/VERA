using SkiaSharp;

using Vera.Core;

namespace Vera.Vision;

/// <summary>Tells from the picture whether something looks greyed out, as apps show what can't be used now.</summary>
public static class GreyedOut
{
    // Words to read have at least 4.5 by the web's rules, big ones 3; what is off is left below that on purpose.
    private const double Pale = 3;

    // Under this there are no words to see at all.
    private const double Nothing = 1.15;

    // How far apart a grey's red, green and blue may be. A coloured button with pale words on it is one to press.
    private const int Colourless = 40;

    // Letters cover about a tenth of their box; a few stray pixels aren't words.
    private const double Ink = 0.02;

    /// <summary>Whether the words in this area are pale grey on grey; null when there are none to see, or nothing to look at.</summary>
    /// <param name="png">A picture of the window.</param>
    /// <param name="area">The area, from the window's top-left corner.</param>
    /// <param name="windowWidth">The window's width; the picture can be bigger than the window (Retina).</param>
    public static bool? Looks(ReadOnlyMemory<byte> png, ScreenRect area, int windowWidth)
    {
        ArgumentNullException.ThrowIfNull(area);
        using var picture = png.IsEmpty || windowWidth <= 0 ? null : SKBitmap.Decode(png.Span);
        if (picture is null)
        {
            return null;
        }

        var scale = (float)picture.Width / windowWidth;
        var pixels = SKRectI.Ceiling(SKRect.Create(area.X * scale, area.Y * scale, area.Width * scale, area.Height * scale), outwards: true);
        if (!pixels.IntersectsWith(picture.Info.Rect))
        {
            return null;
        }

        pixels.Intersect(picture.Info.Rect);
        var byBrightness = new List<SKColor>[256];
        for (var y = pixels.Top; y < pixels.Bottom; y++)
        {
            for (var x = pixels.Left; x < pixels.Right; x++)
            {
                var color = picture.GetPixel(x, y);
                (byBrightness[((299 * color.Red) + (587 * color.Green) + (114 * color.Blue)) / 1000] ??= []).Add(color);
            }
        }

        // What there is most of is behind the words; the words are what is farthest from it, lighter or darker.
        var behind = Mean(byBrightness.OfType<List<SKColor>>().MaxBy(c => c.Count)!);
        var enough = Math.Max(1, (int)(Ink * pixels.Width * pixels.Height));
        var (dark, light) = (Farthest(byBrightness.OfType<List<SKColor>>(), enough), Farthest(byBrightness.OfType<List<SKColor>>().Reverse(), enough));
        var words = Contrast(behind, dark) >= Contrast(behind, light) ? dark : light;
        var contrast = Contrast(behind, words);
        return contrast < Nothing ? null : contrast < Pale && IsGrey(behind) && IsGrey(words);
    }

    private static (double R, double G, double B) Farthest(IEnumerable<List<SKColor>> fromOneEnd, int enough) =>
        Mean([.. fromOneEnd.SelectMany(c => c).Take(enough)]);

    private static (double R, double G, double B) Mean(List<SKColor> colors) =>
        (colors.Average(c => c.Red), colors.Average(c => c.Green), colors.Average(c => c.Blue));

    private static bool IsGrey((double R, double G, double B) c) =>
        Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) <= Colourless;

    // The web's contrast ratio, from 1 to 21.
    private static double Contrast((double R, double G, double B) a, (double R, double G, double B) b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance((double R, double G, double B) c)
    {
        return (0.2126 * Linear(c.R)) + (0.7152 * Linear(c.G)) + (0.0722 * Linear(c.B));

        static double Linear(double channel) => channel / 255 is <= 0.04045 and var low ? low / 12.92 : Math.Pow(((channel / 255) + 0.055) / 1.055, 2.4);
    }
}
