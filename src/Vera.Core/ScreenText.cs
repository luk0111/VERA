namespace Vera.Core;

/// <summary>A line of text read off the screen, e.g. by text recognition (OCR), and where it is.</summary>
/// <param name="Bounds">
/// In <see cref="ScreenState.Texts"/>, the same space as <see cref="UiElement.Bounds"/> (the window's corner added).
/// From an <see cref="ITextReader"/>, in the picture's own pixels.
/// </param>
/// <param name="Confidence">How sure the reader is, from 0 to 1.</param>
/// <param name="Words">Where each word of <paramref name="Text"/> is, in the same space as <paramref name="Bounds"/>; null when the reader can't tell.
/// Lets a picture cover one private word instead of its whole line (#31).</param>
public sealed record ScreenText(string Text, ScreenRect Bounds, double Confidence, IReadOnlyList<TextPiece>? Words = null)
{
    /// <summary>The line and its words in another space, e.g. from the picture's pixels to the screen's.</summary>
    public ScreenText Moved(Func<ScreenRect, ScreenRect> move)
    {
        ArgumentNullException.ThrowIfNull(move);
        return this with { Bounds = move(Bounds), Words = Words?.Select(w => w with { Bounds = move(w.Bounds) }).ToList() };
    }

    /// <summary>Without spaces at the ends; the words still point at their letters.</summary>
    public ScreenText Trimmed()
    {
        var text = Text.Trim();
        var cut = Text.Length - Text.TrimStart().Length;
        return this with
        {
            Text = text,
            Words = Words?.Where(w => w.Start >= cut && w.Start - cut + w.Length <= text.Length).Select(w => w with { Start = w.Start - cut }).ToList(),
        };
    }
}

/// <summary>A word of a <see cref="ScreenText"/>: where it starts in the line's text, how many characters it has, and where it is.</summary>
public sealed record TextPiece(int Start, int Length, ScreenRect Bounds)
{
    /// <summary>Places words a reader gave one by one (Windows does) in their line's text, in order.</summary>
    /// <returns>Null when a word isn't found in the line, so nothing is placed wrong.</returns>
    public static IReadOnlyList<TextPiece>? Locate(string text, IEnumerable<(string Word, ScreenRect Bounds)> words)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(words);
        var pieces = new List<TextPiece>();
        var from = 0;
        foreach (var (word, bounds) in words)
        {
            var at = word.Length == 0 ? -1 : text.IndexOf(word, from, StringComparison.Ordinal);
            if (at < 0)
            {
                return null;
            }

            pieces.Add(new TextPiece(at, word.Length, bounds));
            from = at + word.Length;
        }

        return pieces;
    }
}
