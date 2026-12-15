using System.Text;
using System.Text.RegularExpressions;

namespace Vera.Llm.Sensitive;

/// <summary>What a keyword's value must look like to be covered.</summary>
internal enum ValueKind
{
    /// <summary>An AWB, a CNP, a card number: the value counts only when it has a digit.</summary>
    Number,

    /// <summary>A password, an address: any text counts.</summary>
    Text,
}

/// <param name="End">The index just after the keyword in the line.</param>
internal sealed record KeywordMatch(int End, ValueKind Kind);

/// <summary>
/// Words on the screen that say the text next to them is sensitive, in English and Romanian (with or without diacritics), plus the company's own words.
/// The word itself is harmless; <see cref="SensitiveTextFinder"/> decides whether there is a value next to it to cover.
/// </summary>
internal static partial class SensitiveKeywords
{
    /// <summary>The first keyword in <paramref name="line"/>, or null.</summary>
    /// <param name="extra">The company's own words. They count as <see cref="ValueKind.Text"/>.</param>
    public static KeywordMatch? FindIn(string line, IReadOnlyCollection<string> extra)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(extra);

        // One letter for one letter, so an index in the plain copy is the same index in the line.
        var plain = WithoutDiacritics(line);
        KeywordMatch? first = null;
        var firstStart = int.MaxValue;

        void Consider(Match m, ValueKind kind)
        {
            if (m.Success && m.Index < firstStart)
            {
                firstStart = m.Index;
                first = new KeywordMatch(m.Index + m.Length, kind);
            }
        }

        Consider(NumberWords().Match(plain), ValueKind.Number);
        Consider(TextWords().Match(plain), ValueKind.Text);
        Consider(Pin().Match(plain), ValueKind.Number);
        foreach (var word in extra.Where(w => !string.IsNullOrWhiteSpace(w)))
        {
            Consider(Regex.Match(plain, Whole(WithoutDiacritics(word.Trim())), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), ValueKind.Text);
        }

        return first;
    }

    // A word on its own: no letter or digit right before or after it. Spaces inside a phrase may be missing or doubled, as OCR reads them.
    private static string Whole(string phrase) =>
        $@"(?<![\p{{L}}\p{{N}}]){string.Join(@"\s*", phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape))}(?![\p{{L}}\p{{N}}])";

    internal static string WithoutDiacritics(string text)
    {
        var chars = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            chars.Append(c switch
            {
                // Romanian letters, and the look-alikes OCR in another language reads for them (Windows in English reads "ă" as "ä").
                'ă' or 'â' or 'ä' or 'à' or 'á' or 'ã' or 'å' => 'a',
                'Ă' or 'Â' or 'Ä' or 'À' or 'Á' or 'Ã' or 'Å' => 'A',
                'î' or 'ï' or 'í' or 'ì' => 'i',
                'Î' or 'Ï' or 'Í' or 'Ì' => 'I',
                'ș' or 'ş' or 'š' => 's',
                'Ș' or 'Ş' or 'Š' => 'S',
                'ț' or 'ţ' => 't',
                'Ț' or 'Ţ' => 'T',
                'ñ' => 'n',
                _ => c,
            });
        }

        return chars.ToString();
    }

    // Longer phrases first, so "card number" wins over a shorter word inside it. "nr." alone is too common, so only "nr. card", "nr. cont", "nr. buletin".
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}])(?:verification\s*code|security\s*code|cod\s*de\s*verificare|cod\s*verificare|cod\s*de\s*securitate|carte\s*de\s*identitate|nr\.\s*buletin|id\s*number|id\s*card|driver'?s\s*licen[cs]e|permis\s*de\s*conducere|date\s*of\s*birth|data\s*nasterii|card\s*number|numar\s*card|nr\.\s*card|account\s*number|numar\s*cont|nr\.\s*cont|cont\s*bancar|tracking\s*number|numar\s*de\s*urmarire|passport|pasaport|buletin|seria|serie|otp|cvv|cvc|cnp|ssn|[i1l]ban|awb|phone|telefon|mobil)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberWords();

    // The password words match those the text reading uses (PasswordWords, #135), including "pass word" as OCR sometimes reads it.
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}])(?:pass\s?words?|pass\s?codes?|pass\s?phrases?|passwd|pwd|parol(?:a|e|ei|ele|elor)|mot\s*de\s*passe|contrasena|passwort|kennwort|api\s*key|cheie\s*api|token|secret|salary|salariu|address|adresa|e-?mail)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TextWords();

    // Only in capitals: "pin" is an ordinary word.
    [GeneratedRegex(@"(?<![\p{L}\p{N}])PIN(?![\p{L}\p{N}])", RegexOptions.CultureInvariant)]
    private static partial Regex Pin();
}
