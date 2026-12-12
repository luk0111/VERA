using System.Buffers.Binary;

using Vera.Core;

namespace Vera.Application;

/// <summary>
/// Adds the text read off a screen to it: every line to <see cref="ScreenState.Texts"/>, and the lines that aren't a button's or field's own label
/// to the numbered list after the elements (<see cref="TextLines"/>), so checks can find plain text such as an error message (#60).
/// Read the screen through <see cref="SecretTrail.Hide"/> first: secrets VERA typed are then painted over and can't be read back.
/// </summary>
internal static class ScreenTextReading
{
    /// <returns>The screen with its text, or the same screen when there is no reader, nothing to read, or the system can't read text.</returns>
    public static async Task<ScreenState> AddAsync(ITextReader? reader, ScreenState screen, CancellationToken ct)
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
            .Select(t => t with
            {
                Text = t.Text.Trim(),
                Bounds = new ScreenRect(
                    window.X + Scaled(t.Bounds.X, scale), window.Y + Scaled(t.Bounds.Y, scale), Scaled(t.Bounds.Width, scale), Scaled(t.Bounds.Height, scale)),
            })
            .ToList();

        var elements = screen.Elements.ToList();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in texts.Where(t => !IsLabelOf(t, screen.Elements)))
        {
            var locator = $"{TextLines.Role}:{text.Text}";
            seen[locator] = seen.GetValueOrDefault(locator) + 1;
            elements.Add(new UiElement(
                elements.Count, TextLines.Role, text.Text, text.Bounds, IsEnabled: true, Locators.Counted(locator, seen[locator]), text.Text, ElementSource.Vision, seen[locator]));
        }

        return screen with { Elements = elements, Texts = texts };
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
}
