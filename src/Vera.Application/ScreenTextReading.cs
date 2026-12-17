using System.Buffers.Binary;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Application;

/// <summary>
/// Adds the text read off a screen to it: every line to <see cref="ScreenState.Texts"/>, and the lines that aren't a button's or field's own label
/// to the numbered list after the elements (<see cref="TextLines"/>), so checks can find plain text such as an error message (#60).
/// Read the screen through <see cref="SecretTrail.Hide"/> first: secrets VERA typed are then painted over and can't be read back.
/// <para>
/// Text recognition reads a password once it is shown, and doesn't know which text is typed in which field (found 24 Nov). So when a window
/// involves a password, none of its text is listed (<see cref="KeptBack"/>); it stays in <see cref="ScreenState.Texts"/>, which only checks on this computer use.
/// In other windows, text in or next to a login field, and a bare number after the word "code", are listed as hidden.
/// </para>
/// </summary>
internal static partial class ScreenTextReading
{
    private const string Hidden = "[hidden]";
    private const string Code = "[code]";

    /// <summary>How many lines after one that mentions a code a bare number still counts as that code: mail often puts it on a line of its own.</summary>
    private const int LinesAfterCodeWord = 3;

    /// <param name="listLines">False when the window's elements are its lines of text already (read with OCR in Pure Computer Vision):
    /// then the text only goes to <see cref="ScreenState.Texts"/>, for exact-text checks, and nothing is listed twice.</param>
    /// <returns>The screen with its text, or the same screen when there is no reader, nothing to read, or the system can't read text.</returns>
    public static async Task<ScreenState> AddAsync(ITextReader? reader, ScreenState screen, CancellationToken ct, bool listLines = true)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (reader is null || screen.Elements.Count == 0 || PngWidth(screen.ScreenshotPng.Span) is not { } pictureWidth)
        {
            return screen;
        }

        IReadOnlyList<ScreenText> read;
        try
        {
            read = await reader.ReadAsync(screen.ScreenshotPng, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Text is extra help: if it can't be read, VERA works with the elements, as before.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return screen;
        }

        // From the picture's pixels to the space element bounds are in: the window's corner, and its size if the picture is bigger (Retina).
        var window = screen.Elements[0].Bounds;
        var scale = window.Width > 0 ? (double)window.Width / pictureWidth : 1;
        var texts = read
            .Where(t => !string.IsNullOrWhiteSpace(t.Text))
            .Select(t => t.Trimmed().Moved(b => new ScreenRect(
                window.X + Scaled(b.X, scale), window.Y + Scaled(b.Y, scale), Scaled(b.Width, scale), Scaled(b.Height, scale))))
            .ToList();

        if (!listLines || InvolvesPassword(screen.WindowTitle, screen.Elements, texts))
        {
            return screen with { Texts = texts };
        }

        var elements = screen.Elements.ToList();
        var next = elements.Max(e => e.Id) + 1;
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in Clean(texts, screen.Elements).Where(t => !IsLabelOf(t, screen.Elements)))
        {
            var locator = $"{TextLines.Role}:{text.Text}";
            seen[locator] = seen.GetValueOrDefault(locator) + 1;
            elements.Add(new UiElement(
                next++, TextLines.Role, text.Text, text.Bounds, IsEnabled: true, Locators.Counted(locator, seen[locator]), text.Text, ElementSource.Vision, seen[locator]));
        }

        return screen with { Elements = elements, Texts = texts };
    }

    /// <summary>The lines that may be listed or sent to a model: none when the window involves a password, otherwise the lines with login values and codes hidden. Boxes stay as they are.</summary>
    internal static IReadOnlyList<ScreenText> Listable(string windowTitle, IReadOnlyList<ScreenText> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var list = lines.ToList();
        return InvolvesPassword(windowTitle ?? "", [], list) ? [] : Clean(list, []);
    }

    /// <summary>True when VERA read text on the screen but listed none of it, because the window involves a password.</summary>
    public static bool KeptBack(ScreenState screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Texts.Count > 0 && !screen.Elements.Any(TextLines.Is) && InvolvesPassword(screen.WindowTitle, screen.Elements, [.. screen.Texts]);
    }

    // A password field, a password word anywhere, or a sign-in title. Better to lose harmless text than to guess which word is the password.
    private static bool InvolvesPassword(string title, IReadOnlyList<UiElement> elements, List<ScreenText> texts) =>
        SignInTitle().IsMatch(title)
        || PasswordWords.Mentions(title)
        || elements.Any(e => IsField(e) && PasswordWords.Mentions(e.Name))
        || texts.Any(t => PasswordWords.Mentions(t.Text));

    // The lines, with what is typed in login fields and codes on their own line hidden. Lines and elements are both in screen space here.
    private static List<ScreenText> Clean(List<ScreenText> lines, IReadOnlyList<UiElement> elements)
    {
        var loginFields = elements.Where(e => IsField(e) && LoginName().IsMatch(e.Name)).Select(e => e.Bounds).ToList();
        var labels = lines.Where(l => LoginLabel().IsMatch(l.Text)).ToList();

        var cleaned = new List<ScreenText>(lines.Count);
        var sinceCodeWord = int.MaxValue;
        foreach (var line in lines)
        {
            sinceCodeWord = CodeWord().IsMatch(line.Text) ? 0 : sinceCodeWord == int.MaxValue ? sinceCodeWord : sinceCodeWord + 1;
            if (!labels.Contains(line) && (loginFields.Exists(f => CentreIsInside(line.Bounds, f)) || labels.Exists(l => IsValueOf(l.Bounds, line.Bounds))))
            {
                cleaned.Add(line with { Text = Hidden, Words = null });
            }
            else if (sinceCodeWord is > 0 and <= LinesAfterCodeWord && BareNumber().IsMatch(line.Text))
            {
                cleaned.Add(line with { Text = Code, Words = null });
            }
            else
            {
                cleaned.Add(line);
            }
        }

        return cleaned;
    }

    private static bool IsField(UiElement e) => e.Role is "Edit" or "ComboBox" or "Document";

    // A field's value is drawn under its label, or to the right of it on the same row.
    private static bool IsValueOf(ScreenRect label, ScreenRect line)
    {
        var below = line.Y - label.Y;
        var isUnder = below > label.Height / 2 && below <= label.Height * 3 && line.X < label.X + label.Width && line.X + line.Width > label.X;
        var isBeside = Math.Abs(below) <= label.Height / 2 && line.X >= label.X + label.Width;
        return isUnder || isBeside;
    }

    private static bool CentreIsInside(ScreenRect r, ScreenRect area)
    {
        var x = r.X + (r.Width / 2);
        var y = r.Y + (r.Height / 2);
        return x >= area.X && x < area.X + area.Width && y >= area.Y && y < area.Y + area.Height;
    }

    /// <summary>Why VERA doesn't act on a line of text it read: the Windows and Mac adapters act only on what the system listed.</summary>
    public static string CantActOn(UiElement text) =>
        $"{ElementFinder.Describe(text)} is text VERA read on the screen, not a button or field, so VERA can't click it yet.";

    // A button's or field's own label, read again: listing it twice would make Gemini pick the text instead of the button.
    private static bool IsLabelOf(ScreenText text, IReadOnlyList<UiElement> elements)
    {
        var (x, y) = (text.Bounds.X + (text.Bounds.Width / 2), text.Bounds.Y + (text.Bounds.Height / 2));
        return elements.Any(e => e.Id > 0
            && x >= e.Bounds.X && x < e.Bounds.X + e.Bounds.Width && y >= e.Bounds.Y && y < e.Bounds.Y + e.Bounds.Height
            && (Has(e.Name, text.Text) || Has(text.Text, e.Name) || Has(e.Value, text.Text)));
    }

    private static bool Has(string? where, string what) =>
        !string.IsNullOrWhiteSpace(where) && !string.IsNullOrWhiteSpace(what) && where.Contains(what, StringComparison.OrdinalIgnoreCase);

    private static int Scaled(int value, double scale) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);

    // A PNG's width is in its first chunk (IHDR), at byte 16, big-endian. Null when it isn't a PNG.
    private static int? PngWidth(ReadOnlySpan<byte> png)
    {
        ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        return png.Length >= 24 && png[..8].SequenceEqual(signature) && BinaryPrimitives.ReadInt32BigEndian(png[16..20]) is > 0 and var width ? width : null;
    }

    [GeneratedRegex(@"\b(sign\s?-?in|log\s?-?in|sign\s?-?up|autentificare|conectare)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SignInTitle();

    [GeneratedRegex(@"\b(user\s*name|user|log\s*in|e-?mail|account|utilizator)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginName();

    // The whole line, so a heading such as "Account settings" isn't taken for a label.
    [GeneratedRegex(@"^\s*(user\s?name|user\s?id|e-?mail(\s+address)?|account\s+name|(nume\s+(de\s+)?)?utilizator)\s*\*?\s*:?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginLabel();

    [GeneratedRegex(@"\b(code|codes|cod|codul|otp|verification|verificare|confirmation|confirmare|2fa)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeWord();

    [GeneratedRegex(@"^\s*(\d[ -]?){3,7}\d\s*$")]
    private static partial Regex BareNumber();
}
