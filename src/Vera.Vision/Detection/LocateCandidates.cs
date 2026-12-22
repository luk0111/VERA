using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>Picks the lines of text read off the picture that might be the element a tester describes.</summary>
public static partial class LocateCandidates
{
    /// <summary>
    /// The read lines that might be the described element, at most <paramref name="max"/>: lines that are just the name first, then lines with the name as a whole word,
    /// then lines that only contain it; top-left first in each group. Case and accents are ignored, because OCR may read "ă" as "ä".
    /// A name of 4 or more letters also matches a word OCR split in two. When nothing was read as text (the model listed the elements), the detected elements' names are matched instead.
    /// </summary>
    public static IReadOnlyList<UiElement> Match(IReadOnlyList<UiElement> elements, string description, int max = 8)
    {
        var name = Clean(description);
        if (name.Length == 0)
        {
            return [];
        }

        var pool = elements.Any(e => e.Id >= 1 && e.Role == VisionRoles.ReadText)
            ? elements.Where(e => e.Id >= 1 && e.Role == VisionRoles.ReadText)
            : elements.Where(e => e.Id >= 1 && e.Source == ElementSource.Vision);
        var packed = Squash(name);
        var word = new Regex($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", RegexOptions.CultureInvariant);
        return [.. pool
            .Select(e => (Element: e, Rank: Rank(Fold(e.Name), name, packed, word)))
            .Where(x => x.Rank >= 0)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Element.Bounds.Y)
            .ThenBy(x => x.Element.Bounds.X)
            .Select(x => x.Element)
            .Take(max)];
    }

    /// <summary>
    /// The words of a read line that the description names, e.g. "File" in "File Edit Selection View", as the first and last word's index in <paramref name="words"/>.
    /// Case, accents and punctuation at a word's ends are ignored. Null when the description names the whole line, no run of its words, or a run shown twice:
    /// then the line is acted on as a whole.
    /// </summary>
    /// <param name="line">The line's text, which the words point into.</param>
    /// <param name="words">Where each word of the line is.</param>
    public static (int First, int Last)? NamedWords(string line, IReadOnlyList<TextPiece> words, string description)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(description);
        var wanted = Whitespace().Split(Clean(description)).Select(Bare).Where(w => w.Length > 0).ToList();
        if (wanted.Count == 0 || wanted.Count >= words.Count)
        {
            return null;
        }

        var shown = words.Select(w => w.Start >= 0 && w.Length > 0 && w.Start + w.Length <= line.Length ? Bare(Fold(line.Substring(w.Start, w.Length))) : null).ToList();
        var found = Enumerable.Range(0, words.Count - wanted.Count + 1)
            .Where(i => wanted.Select((w, k) => shown[i + k] == w).All(same => same))
            .ToList();
        return found.Count == 1 ? (found[0], found[0] + wanted.Count - 1) : null;

        static string Bare(string word) => word.Trim().Trim([.. word.Where(c => !char.IsLetterOrDigit(c))]);
    }

    // 0: the whole line, 1: a whole word of it, 2: only a part; -1: no match.
    private static int Rank(string line, string name, string packed, Regex word)
    {
        if (line == name)
        {
            return 0;
        }

        if (word.IsMatch(line))
        {
            return 1;
        }

        if (line.Contains(name, StringComparison.Ordinal) || (packed.Length >= 4 && Squash(line).Contains(packed, StringComparison.Ordinal)))
        {
            return 2;
        }

        return -1;
    }

    private static string Clean(string description)
    {
        var text = Article().Replace(description.Trim(), "");
        text = text.Trim('"', '\'', '\u201C', '\u201D', '\u2018', '\u2019', ' ');
        text = LeadingRoleWord().Replace(text, "");
        text = RoleWord().Replace(text, "");
        text = text.Trim('"', '\'', '\u201C', '\u201D', '\u2018', '\u2019', ' ');
        return Fold(text);
    }

    /// <summary>Lower case, without accents: "Ă", "ä" and "â" all become "a".</summary>
    private static string Fold(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC).Trim();
    }

    private static string Squash(string text) => Whitespace().Replace(text, "");

    [GeneratedRegex(@"^(?:the|an?)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Article();

    // Roles of two words come first, so "Email text field" loses "text field", not only "field".
    [GeneratedRegex(
        @"\s+(?:text\s+field|text\s+box|input\s+field|search\s+box|edit\s+box|text\s+area|check\s+box|combo\s+box|button|field|link|tab|menu|icon|checkbox|text|item|combo|radio)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoleWord();

    // As at the end, roles of two words come first: "text field Email" loses "text field", not only "text".
    [GeneratedRegex(
        @"^(?:text\s+field|text\s+box|input\s+field|search\s+box|edit\s+box|text\s+area|check\s+box|combo\s+box|button|field|link|tab|menu|icon|checkbox|text|item|combo|radio)\s+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LeadingRoleWord();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}
