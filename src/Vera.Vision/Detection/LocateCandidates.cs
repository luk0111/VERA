using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>Picks the lines of text read off the picture that might be the element a tester describes.</summary>
public static partial class LocateCandidates
{
    /// <summary>
    /// The read lines whose text contains the description, top-left first, at most <paramref name="max"/>.
    /// Case, accents and spaces are ignored, because OCR may read "ă" as "ä" or split a word.
    /// </summary>
    public static IReadOnlyList<UiElement> Match(IReadOnlyList<UiElement> elements, string description, int max = 8)
    {
        var name = Clean(description);
        if (name.Length == 0)
        {
            return [];
        }

        var packed = Squash(name);
        return [.. elements
            .Where(e => e.Id >= 1 && e.Role == VisionRoles.ReadText)
            .Where(e => Fold(e.Name).Contains(name, StringComparison.Ordinal) || Squash(Fold(e.Name)).Contains(packed, StringComparison.Ordinal))
            .OrderBy(e => e.Bounds.Y)
            .ThenBy(e => e.Bounds.X)
            .Take(max)];
    }

    private static string Clean(string description)
    {
        var text = Article().Replace(description.Trim(), "");
        text = RoleWord().Replace(text, "");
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

    [GeneratedRegex(@"\s+(?:button|field|link|tab|menu|icon|checkbox)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoleWord();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}
