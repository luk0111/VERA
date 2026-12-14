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
    // Screen pixels each box reaches past what it covers: text recognition's boxes hug the letters, and their edges showed.
    private const int Margin = 3;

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

    /// <summary>
    /// <see cref="Cover"/>, after reading the picture's text with <paramref name="reader"/> when no text was read yet (in steps that act, VERA reads none),
    /// so a line with personal data is covered in every picture. Then the check: the covered picture is read once more, as it is about to be sent,
    /// and what is still private on it is covered too. What is read is used only to cover; the screen's <see cref="ScreenState.Texts"/> stay as they were.
    /// Text that can't be read leaves what is known covered.
    /// </summary>
    public static async Task<ScreenState> CoverAsync(ScreenState screen, IReadOnlyCollection<string> hideWords, ITextReader? reader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        if (reader is null || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty)
        {
            return Cover(screen, hideWords);
        }

        var covered = screen.Texts.Count > 0
            ? Cover(screen, hideWords)
            : await ReadAsync(screen, reader, ct).ConfigureAwait(false) is { } read
                ? Cover(screen with { Texts = InScreenSpace(read, screen) }, hideWords) with { Texts = screen.Texts }
                : Cover(screen, hideWords);
        return await CheckAsync(covered, hideWords, reader, ct).ConfigureAwait(false);
    }

    /// <summary>What to cover, in screen pixels.</summary>
    public static IReadOnlyList<ScreenRect> Areas(ScreenState screen, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);

        // Never the window itself, nor an area as big as a panel: that would black out the picture. The lines inside it are covered one by one.
        var window = screen.Elements.Count > 0 ? screen.Elements[0].Bounds : null;
        var elements = screen.Elements
            .Where(e => e.Id >= 1 && !CoveredByWords(e, screen.Texts)
                && (IsPassword(e) || (!IsBig(e.Bounds, window) && (IsTypedLogin(e) || Has(e.Name, hideWords) || Has(e.Value, hideWords)))))
            .Select(e => e.Bounds);

        // Text read, listed or not (in a window about a password it isn't): only its private words when the reader placed them.
        var lines = screen.Texts.Where(t => Has(t.Text, hideWords)).SelectMany(t => PrivateWords(t, hideWords) ?? [t.Bounds]);
        return [.. elements.Concat(lines).Distinct()];
    }

    /// <summary>The words of <paramref name="line"/> that hold its private parts; null when one part isn't in any word, so the whole line is covered.</summary>
    private static List<ScreenRect>? PrivateWords(ScreenText line, IReadOnlyCollection<string> hideWords)
    {
        if (line.Words is not { Count: > 0 } words)
        {
            return null;
        }

        var covered = new List<ScreenRect>();
        foreach (var span in PersonalData.Spans(line.Text, hideWords))
        {
            var touched = words.Where(w => w.Start < span.Start + span.Length && span.Start < w.Start + w.Length).ToList();
            if (touched.Count == 0)
            {
                return null;
            }

            covered.AddRange(touched.Select(w => w.Bounds));
        }

        return covered.Count == 0 ? null : covered;
    }

    // A line text reading listed as an element, whose own line with the same text and place has word places: the line covers only its words.
    // Not when text reading put a placeholder in it (a login value, a code on its own line): that copy is covered whole.
    private static bool CoveredByWords(UiElement e, IReadOnlyList<ScreenText> texts) =>
        TextLines.Is(e) && texts.Any(t => t.Words is { Count: > 0 } && t.Bounds == e.Bounds && string.Equals(t.Text, e.Name, StringComparison.Ordinal));

    // A password field, whatever is in it.
    private static bool IsPassword(UiElement e) => IsField(e) && PasswordWords.Mentions(e.Name);

    // A login field once something is typed in it. Not a big text area named like one ("Email message"): that is checked for its size first.
    private static bool IsTypedLogin(UiElement e) => IsField(e) && LoginField().IsMatch(e.Name) && !string.IsNullOrEmpty(e.Value);

    // Personal data by the text rules, or a placeholder text reading put where a login value or a code was.
    private static bool Has(string? text, IReadOnlyCollection<string> hideWords) =>
        !string.IsNullOrEmpty(text)
        && (Placeholders.Any(p => text.Contains(p, StringComparison.Ordinal)) || !string.Equals(PersonalData.Hide(text, hideWords), text, StringComparison.Ordinal));

    private static readonly string[] Placeholders =
        [PersonalData.Hidden, PersonalData.Code, PersonalData.Email, PersonalData.Phone, PersonalData.CardNumber, PersonalData.Iban, PersonalData.Password];

    // More than a quarter of the window.
    private static bool IsBig(ScreenRect area, ScreenRect? window) =>
        window is not null && (long)area.Width * area.Height * 4 > (long)window.Width * window.Height;

    // Not "Document": a web page is one, and covering it would black out the page.
    private static bool IsField(UiElement e) => e.Role is "Edit" or "ComboBox";

    // The covered copy, read as it is about to be sent: a line still private gets its private words covered, or all of it when they can't be placed.
    private static async Task<ScreenState> CheckAsync(ScreenState covered, IReadOnlyCollection<string> hideWords, ITextReader reader, CancellationToken ct)
    {
        if (await ReadAsync(covered, reader, ct).ConfigureAwait(false) is not { } read)
        {
            return covered;
        }

        var areas = InScreenSpace(read, covered)
            .Where(line => PersonalData.Spans(line.Text, hideWords).Count > 0)
            .SelectMany(line => PrivateWords(line, hideWords) ?? [line.Bounds])
            .ToList();
        return areas.Count == 0 ? covered : covered with { ScreenshotPng = Paint(covered.ScreenshotPng, covered.Elements[0].Bounds, areas) };
    }

    // Null when the text can't be read: covering what is known is better than sending nothing.
    private static async Task<IReadOnlyList<ScreenText>?> ReadAsync(ScreenState screen, ITextReader reader, CancellationToken ct)
    {
        try
        {
            return await reader.ReadAsync(screen.ScreenshotPng, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The fields are still covered.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    // From the picture's pixels to the screen's, as the element bounds are.
    private static List<ScreenText> InScreenSpace(IReadOnlyList<ScreenText> read, ScreenState screen)
    {
        var window = screen.Elements[0].Bounds;
        using var codec = SKCodec.Create(new MemoryStream(screen.ScreenshotPng.ToArray()));
        var scale = codec is not null && codec.Info.Width > 0 && window.Width > 0 ? (double)window.Width / codec.Info.Width : 1;
        return [.. read.Select(t => t.Moved(b => new ScreenRect(
            window.X + (int)Math.Round(b.X * scale), window.Y + (int)Math.Round(b.Y * scale),
            (int)Math.Ceiling(b.Width * scale), (int)Math.Ceiling(b.Height * scale))))];
    }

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
                canvas.DrawRect(
                    (area.X - window.X - Margin) * scaleX, (area.Y - window.Y - Margin) * scaleY, (area.Width + (2 * Margin)) * scaleX, (area.Height + (2 * Margin)) * scaleY, black);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    [GeneratedRegex(@"\b(user\s*name|username|user|login|log\s*in|e-?mail|account|account\s*name|utilizator)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginField();
}
