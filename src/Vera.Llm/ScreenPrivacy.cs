using System.Text.RegularExpressions;

using SkiaSharp;

using Vera.Core;

namespace Vera.Llm;

/// <summary>
/// Covers private things on the screenshot with plain black boxes, before it goes to a model that doesn't run on this computer (#31).
/// It goes by what VERA read in the window: password fields, what is typed in login fields, and (#142) the elements and lines of text
/// with personal data, by the same rules <see cref="PersonalData"/> hides them by in text, so the picture and the text match.
/// </summary>
public static partial class ScreenPrivacy
{
    /// <summary>The screen with its screenshot covered; the same screen when nothing on it is private.</summary>
    /// <param name="hideWords">The tester's own words to hide, as for <see cref="PersonalData.Hide"/>.</param>
    public static ScreenState Cover(ScreenState screen, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        var areas = Areas(screen, hideWords);
        if (areas.Count == 0 || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty)
        {
            return screen;
        }

        return screen with { ScreenshotPng = Paint(screen.ScreenshotPng, screen.Elements[0].Bounds, areas) };
    }

    /// <summary>What to cover, in screen pixels.</summary>
    public static IReadOnlyList<ScreenRect> Areas(ScreenState screen, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);

        // Never the window itself: that would black out the whole picture.
        return [.. screen.Elements.Where(e => e.Id >= 1 && IsPrivate(e)).Select(e => e.Bounds)];
    }

    // A password field, whatever is in it; a login field once something is typed in it.
    private static bool IsPrivate(UiElement e) =>
        IsField(e) && (PasswordWords.Mentions(e.Name) || (LoginField().IsMatch(e.Name) && !string.IsNullOrEmpty(e.Value)));

    // Not "Document": a web page is one, and covering it would black out the page.
    private static bool IsField(UiElement e) => e.Role is "Edit" or "ComboBox";

    // The picture may have more pixels than the window has screen pixels (two per point on a Retina Mac).
    private static byte[] Paint(ReadOnlyMemory<byte> png, ScreenRect window, IReadOnlyList<ScreenRect> areas)
    {
        using var bitmap = SKBitmap.Decode(png.ToArray()) ?? throw new ArgumentException("The screenshot is not an image.", nameof(png));
        var scaleX = window.Width > 0 ? (float)bitmap.Width / window.Width : 1f;
        var scaleY = window.Height > 0 ? (float)bitmap.Height / window.Height : 1f;
        using (var canvas = new SKCanvas(bitmap))
        using (var black = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill })
        {
            foreach (var area in areas)
            {
                canvas.DrawRect((area.X - window.X) * scaleX, (area.Y - window.Y) * scaleY, area.Width * scaleX, area.Height * scaleY, black);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    [GeneratedRegex(@"\b(user\s*name|username|user|login|log\s*in|e-?mail|account|account\s*name|utilizator)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginField();
}
