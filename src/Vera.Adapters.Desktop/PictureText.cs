using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>Names a spot in a picture of the app from the text around it, for recording steps in Pure CV (#160).</summary>
/// <remarks>Distances are in heights of the text's line, so they fit any font size and screen scaling.</remarks>
internal static class PictureText
{
    /// <summary>The role of a spot that is on a text, e.g. a button's or a menu's.</summary>
    public const string OnText = "";

    /// <summary>The role of a spot with no text on it, named by the nearest text.</summary>
    public const string IconNear = "IconNear";

    /// <summary>The role of a field typed into, named by its label.</summary>
    public const string FieldNear = "FieldNear";

    /// <summary>The role of a field typed into, named by the text above it. Not every such text is its label: over a text area it can be a menu,
    /// and "the field near "File"" made the model pick the menu itself.</summary>
    public const string TextUnder = "TextUnder";

    // Words further apart than this are different things, e.g. two menus of a menu bar.
    public const double WordGap = 0.75;

    // How far a button reaches past its text.
    private const double PaddingX = 2;
    private const double PaddingY = 1;

    // The furthest text that still says where a spot is.
    private const double Near = 12;

    // How far above a field its label can be.
    private const double LabelAbove = 2.5;

    /// <summary>What is at the spot: the text on it, or else the text nearest to it (<c>""</c> when nothing is near).</summary>
    public static (string Role, string Name) At(IReadOnlyList<Piece> pieces, int x, int y)
    {
        return Nearest(pieces, x, y, p => p.OffX(x) <= PaddingX * p.LineHeight && p.OffY(y) <= PaddingY * p.LineHeight) is { } on
            ? (OnText, on.Text)
            : (IconNear, Nearest(pieces, x, y, p => p.Distance(x, y) <= Near * p.LineHeight)?.Text ?? "");
    }

    /// <summary>The label of the field at the spot: on its left, above it, or else the text <see cref="At"/> gives.</summary>
    public static (string Role, string Name) FieldLabel(IReadOnlyList<Piece> pieces, int x, int y) =>
        Label(pieces, x, y) is { } label ? (label.Role, label.Text.Text) : (FieldNear, At(pieces, x, y).Name);

    /// <summary>The text on the left of the field at the spot, or else above it, or null.</summary>
    public static (string Role, Piece Text)? Label(IReadOnlyList<Piece> pieces, int x, int y)
    {
        if (Nearest(pieces, x, y, p => p.Right <= x && p.OffY(y) <= p.LineHeight / 2.0 && p.OffX(x) <= Near * p.LineHeight) is { } left)
        {
            return (FieldNear, left);
        }

        return Nearest(pieces, x, y, p => p.Bottom <= y && p.OffY(y) <= LabelAbove * p.LineHeight && p.Bounds.X <= x && p.OffX(x) <= Near * p.LineHeight) is { } above
            ? (TextUnder, above)
            : null;
    }

    /// <summary>Where the characters from <paramref name="start"/> up to <paramref name="end"/> of the line are; the whole line when the reader didn't place its words.</summary>
    public static ScreenRect PlaceOf(ScreenText line, int start, int end)
    {
        var words = line.Words?.Where(w => w.Start < end && w.Start + w.Length > start).Select(w => w.Bounds).ToList();
        return words is { Count: > 0 } ? Around(words) : line.Bounds;
    }

    private static Piece? Nearest(IReadOnlyList<Piece> pieces, int x, int y, Func<Piece, bool> fits) =>
        pieces.Where(fits).MinBy(p => p.Distance(x, y));

    /// <summary>The lines, split where words are far apart: two labels next to each other are two names. A line without word places stays whole.</summary>
    public static List<Piece> Pieces(IReadOnlyList<ScreenText> lines)
    {
        var pieces = new List<Piece>();
        foreach (var line in lines)
        {
            if (line.Words is not { Count: > 0 } words)
            {
                pieces.Add(new Piece(line.Text, line.Bounds, line.Bounds.Height));
                continue;
            }

            var first = 0;
            for (var i = 1; i <= words.Count; i++)
            {
                if (i == words.Count || words[i].Bounds.X - (words[i - 1].Bounds.X + words[i - 1].Bounds.Width) > WordGap * line.Bounds.Height)
                {
                    pieces.Add(Join(line, words, first, i - 1));
                    first = i;
                }
            }
        }

        return pieces;
    }

    private static Piece Join(ScreenText line, IReadOnlyList<TextPiece> words, int first, int last)
    {
        var (start, end) = (words[first].Start, words[last].Start + words[last].Length);
        return new Piece(line.Text[start..end], PlaceOf(line, start, end), line.Bounds.Height);
    }

    private static ScreenRect Around(List<ScreenRect> bounds)
    {
        var (left, top) = (bounds.Min(b => b.X), bounds.Min(b => b.Y));
        return new ScreenRect(left, top, bounds.Max(b => b.X + b.Width) - left, bounds.Max(b => b.Y + b.Height) - top);
    }

    /// <summary>A text that names one thing.</summary>
    /// <param name="LineHeight">Not the piece's own height: a word without tall letters is lower than its line.</param>
    internal sealed record Piece(string Text, ScreenRect Bounds, int LineHeight)
    {
        public int Right => Bounds.X + Bounds.Width;

        public int Bottom => Bounds.Y + Bounds.Height;

        // How far the spot is left or right of the text, and above or below it; 0 when it isn't.
        public int OffX(int x) => Math.Max(0, Math.Max(Bounds.X - x, x - Right));

        public int OffY(int y) => Math.Max(0, Math.Max(Bounds.Y - y, y - Bottom));

        public double Distance(int x, int y) => Math.Sqrt(((double)OffX(x) * OffX(x)) + ((double)OffY(y) * OffY(y)));
    }
}
