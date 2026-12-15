using Vera.Core;

namespace Vera.Llm.Sensitive;

/// <summary>
/// Turns the lines read off a screenshot into the areas to cover: the value next to a sensitive keyword, and values with a sensitive shape.
/// When in doubt it covers nothing: a test that keeps working matters more than catching every doubtful case.
/// </summary>
public static class SensitiveTextFinder
{
    /// <summary>A value on the line under a keyword is taken only up to this length; longer text is a sentence, not a value.</summary>
    internal const int MaxNextLineLength = 40;

    private static readonly char[] Separators = [':', '-', '=', ' ', '\t', '–'];

    /// <param name="lines">The lines from an <see cref="ITextReader"/>, top to bottom.</param>
    /// <param name="extraKeywords">The company's own keywords.</param>
    /// <returns>The areas, in the same pixels as the lines' boxes.</returns>
    public static IReadOnlyList<ScreenRect> Find(IReadOnlyList<ScreenText> lines, IReadOnlyCollection<string> extraKeywords)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(extraKeywords);

        var areas = new List<ScreenRect>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line.Text) || line.Bounds.Width <= 0)
            {
                continue;
            }

            if (SensitiveKeywords.FindIn(line.Text, extraKeywords) is { } keyword)
            {
                if (ValueOnLine(line.Text, keyword) is { } valueStart)
                {
                    areas.Add(Part(line, valueStart, line.Text.Length - valueStart, toEnd: true));
                }
                else if (line.Text[keyword.End..].Trim(Separators).Length == 0 && ValueBelow(lines, i, keyword.Kind) is { } below)
                {
                    areas.Add(below.Bounds);
                }
            }

            foreach (var (start, length) in SensitiveShapes.FindIn(line.Text))
            {
                areas.Add(Part(line, start, length, toEnd: false));
            }
        }

        return areas;
    }

    private static bool IsValue(string text, ValueKind kind) =>
        kind == ValueKind.Number ? text.Any(char.IsDigit) : text.Any(char.IsLetterOrDigit);

    // Where the value after the keyword starts, or null. A number keyword takes what follows when it has a digit ("AWB 123").
    // A text keyword needs a ":" or "=" before its value: in "Parolă nouă" or "Password reset" the words after it are part of a label.
    private static int? ValueOnLine(string text, KeywordMatch keyword)
    {
        var start = keyword.End;
        if (keyword.Kind == ValueKind.Text)
        {
            var mark = text.IndexOfAny([':', '='], keyword.End);
            if (mark < 0)
            {
                return null;
            }

            start = mark + 1;
        }

        while (start < text.Length && Array.IndexOf(Separators, text[start]) >= 0)
        {
            start++;
        }

        return start < text.Length && IsValue(text[start..], keyword.Kind) ? start : null;
    }

    // The line right under the keyword's line, starting about where it starts, short, and shaped like the value.
    private static ScreenText? ValueBelow(IReadOnlyList<ScreenText> lines, int index, ValueKind kind)
    {
        var keyword = lines[index].Bounds;
        var height = Math.Max(keyword.Height, 1);
        foreach (var line in lines.Skip(index + 1))
        {
            var b = line.Bounds;
            if (b.Y <= keyword.Y || b.Y - (keyword.Y + keyword.Height) > height || Math.Abs(b.X - keyword.X) > height)
            {
                continue;
            }

            var text = line.Text.Trim();
            if (text.Length is 0 or > MaxNextLineLength || !IsValue(text, kind))
            {
                return null;
            }

            // Under a text keyword with no ":" (a heading, a label over a button), only something shaped like a secret counts: one word with a digit or a sign.
            var labelHasColon = lines[index].Text.TrimEnd().EndsWith(':');
            return kind == ValueKind.Number || labelHasColon || (!text.Contains(' ', StringComparison.Ordinal) && text.Any(c => !char.IsLetter(c))) ? line : null;
        }

        return null;
    }

    // The line has one box, so a part's place is estimated by its share of the characters, widened by one character on each side.
    private static ScreenRect Part(ScreenText line, int start, int length, bool toEnd)
    {
        var b = line.Bounds;
        var charWidth = (double)b.Width / line.Text.Length;
        var left = Math.Max(b.X, (int)Math.Floor(b.X + (start - 1) * charWidth));
        var right = toEnd ? b.X + b.Width : Math.Min(b.X + b.Width, (int)Math.Ceiling(b.X + (start + length + 1) * charWidth));
        return new ScreenRect(left, b.Y, right - left, b.Height);
    }
}
