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
    /// <param name="send">Kinds the tester chose to send as they are; null sends none. Password fields are covered whatever it holds.</param>
    public static ScreenState Cover(ScreenState screen, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        var areas = Areas(screen, hideWords, send);
        if (areas.Count == 0 || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty)
        {
            return screen;
        }

        return screen with { ScreenshotPng = Paint(screen.ScreenshotPng, screen.Elements[0].Bounds, areas) };
    }

    /// <summary>
    /// <see cref="Cover"/>, after reading the picture's text with <paramref name="reader"/> when no text was read yet (in steps that act, VERA reads none),
    /// so a line with personal data is covered in every picture. What is read is used only to cover; the screen's <see cref="ScreenState.Texts"/> stay as they were.
    /// Text that can't be read leaves what is known covered.
    /// </summary>
    /// <inheritdoc cref="Cover" path="/param[@name='send']"/>
    public static async Task<ScreenState> CoverAsync(
        ScreenState screen, IReadOnlyCollection<string> hideWords, ITextReader? reader, CancellationToken ct, IReadOnlySet<PrivateKind>? send = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        if (reader is null || screen.Texts.Count > 0 || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty)
        {
            return Cover(screen, hideWords, send);
        }

        IReadOnlyList<ScreenText> read;
        try
        {
            read = await reader.ReadAsync(screen.ScreenshotPng, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Covering what is known is better than sending nothing: the fields are still covered.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return Cover(screen, hideWords, send);
        }

        var covered = Cover(screen with { Texts = InScreenSpace(read, screen) }, hideWords, send);
        return covered with { Texts = screen.Texts };
    }

    /// <summary><see cref="Found"/>, after reading the picture's text when none was read yet, as <see cref="CoverAsync"/> does.</summary>
    public static async Task<IReadOnlySet<PrivateKind>> FoundAsync(ScreenState screen, IReadOnlyCollection<string> hideWords, ITextReader? reader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        if (reader is null || screen.Texts.Count > 0 || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty)
        {
            return Found(screen, hideWords);
        }

        try
        {
            var read = await reader.ReadAsync(screen.ScreenshotPng, ct).ConfigureAwait(false);
            return Found(screen with { Texts = InScreenSpace(read, screen) }, hideWords);
        }
#pragma warning disable CA1031 // Text that can't be read leaves what the elements show.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return Found(screen, hideWords);
        }
    }

    /// <summary>What to cover, in screen pixels.</summary>
    /// <inheritdoc cref="Cover" path="/param[@name='send']"/>
    public static IReadOnlyList<ScreenRect> Areas(ScreenState screen, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);

        // Never the window itself, nor an area as big as a panel: that would black out the picture. The lines inside it are covered one by one.
        var window = screen.Elements.Count > 0 ? screen.Elements[0].Bounds : null;
        var elements = screen.Elements
            .Where(e => e.Id >= 1 && !CoveredByWords(e, screen.Texts)
                && (IsPassword(e) || (!IsBig(e.Bounds, window)
                    && ((IsTypedLogin(e) && send?.Contains(PrivateKind.LoginValue) != true) || Has(e.Name, hideWords, send) || Has(e.Value, hideWords, send)))))
            .Select(e => e.Bounds);

        // Text read, listed or not (in a window about a password it isn't): only its private words when the reader placed them.
        var lines = screen.Texts.Where(t => Has(t.Text, hideWords, send)).SelectMany(t => PrivateWords(t, hideWords, send) ?? [t.Bounds]);
        return [.. elements.Concat(lines).Distinct()];
    }

    /// <summary>The kinds of private things on the screen, to tell the tester. Password fields aren't listed: they are always covered.</summary>
    public static IReadOnlySet<PrivateKind> Found(ScreenState screen, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        var window = screen.Elements.Count > 0 ? screen.Elements[0].Bounds : null;
        var found = new HashSet<PrivateKind>();
        foreach (var e in screen.Elements.Where(e => e.Id >= 1 && !IsPassword(e) && !IsBig(e.Bounds, window)))
        {
            if (IsTypedLogin(e))
            {
                found.Add(PrivateKind.LoginValue);
            }

            found.UnionWith(PersonalData.Kinds(e.Name, hideWords));
            found.UnionWith(PersonalData.Kinds(e.Value ?? "", hideWords));
        }

        foreach (var line in screen.Texts)
        {
            found.UnionWith(PersonalData.Kinds(line.Text, hideWords));
        }

        return found;
    }

    /// <summary>The words of <paramref name="line"/> that hold its private parts; null when one part isn't in any word, so the whole line is covered.</summary>
    private static List<ScreenRect>? PrivateWords(ScreenText line, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send)
    {
        if (line.Words is not { Count: > 0 } words)
        {
            return null;
        }

        var covered = new List<ScreenRect>();
        foreach (var span in PersonalData.Spans(line.Text, hideWords, send))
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

    // Personal data by the text rules, or a placeholder text reading put where a login value or a code was; not of a kind the tester sends.
    private static bool Has(string? text, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send) =>
        !string.IsNullOrEmpty(text) && PersonalData.Spans(text, hideWords, send).Count > 0;

    // More than a quarter of the window.
    private static bool IsBig(ScreenRect area, ScreenRect? window) =>
        window is not null && (long)area.Width * area.Height * 4 > (long)window.Width * window.Height;

    // Not "Document": a web page is one, and covering it would black out the page.
    private static bool IsField(UiElement e) => e.Role is "Edit" or "ComboBox";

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
