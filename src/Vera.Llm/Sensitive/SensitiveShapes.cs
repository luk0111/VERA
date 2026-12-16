using System.Numerics;
using System.Text.RegularExpressions;

namespace Vera.Llm.Sensitive;

/// <summary>
/// Values that are sensitive by their shape alone, with no keyword next to them: CNP, IBAN, card number, email, phone.
/// The numbers must pass their check digit, so a random long number (an order, a price) is left alone.
/// </summary>
internal static partial class SensitiveShapes
{
    private static readonly int[] CnpWeights = [2, 7, 9, 1, 4, 6, 3, 5, 8, 2, 7, 9];

    /// <returns>Where each value is in <paramref name="line"/>, in the order found.</returns>
    public static IReadOnlyList<(int Start, int Length)> FindIn(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var found = new List<(int Start, int Length)>();

        void AddSpan(int start, int length)
        {
            // A value already found (an IBAN holds digits that may look like a card) is not added twice.
            if (!found.Any(f => start < f.Start + f.Length && f.Start < start + length))
            {
                found.Add((start, length));
            }
        }

        void Add(Match m) => AddSpan(m.Index, m.Length);

        foreach (Match m in IbanShape().Matches(line))
        {
            // The pattern may run on into a word after the IBAN ("... 0000 lei"), so the longest valid start of it wins.
            for (var length = m.Length; length >= 15; length--)
            {
                var candidate = line.Substring(m.Index, length);
                if (!candidate.EndsWith(' ') && (m.Index + length == line.Length || !char.IsAsciiLetterOrDigit(line[m.Index + length])) && IsIban(candidate))
                {
                    AddSpan(m.Index, length);
                    break;
                }
            }
        }

        // OCR mixes up O/0, I/1 and B/8, so the check digits can fail on a real IBAN. Written in groups of four it is distinctive enough on its own.
        foreach (Match m in GroupedIbanShape().Matches(line))
        {
            AddSpan(m.Index, m.Length);
        }

        foreach (Match m in CnpShape().Matches(line))
        {
            if (IsCnp(m.Value))
            {
                Add(m);
            }
        }

        foreach (Match m in CardShape().Matches(line))
        {
            if (PassesLuhn(Digits(m.Value)))
            {
                Add(m);
            }
        }

        foreach (Match m in PersonalData.EmailShape().Matches(line))
        {
            Add(m);
        }

        foreach (Match m in PersonalData.PhoneShape().Matches(line))
        {
            Add(m);
        }

        return found;
    }

    /// <summary>13 digits, the first 1–9, with the right control digit.</summary>
    public static bool IsCnp(string digits)
    {
        ArgumentNullException.ThrowIfNull(digits);
        if (digits.Length != 13 || !digits.All(char.IsAsciiDigit) || digits[0] == '0')
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < 12; i++)
        {
            sum += (digits[i] - '0') * CnpWeights[i];
        }

        var control = sum % 11;
        return (control == 10 ? 1 : control) == digits[12] - '0';
    }

    /// <summary>Two letters, two digits, then letters and digits, spaces allowed, passing the mod 97 check.</summary>
    public static bool IsIban(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var iban = text.Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
        if (iban.Length is < 15 or > 34 || !iban.All(char.IsAsciiLetterOrDigit))
        {
            return false;
        }

        var moved = iban[4..] + iban[..4];
        var number = string.Concat(moved.Select(c => char.IsAsciiDigit(c) ? c.ToString() : (c - 'A' + 10).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return BigInteger.Parse(number, System.Globalization.CultureInfo.InvariantCulture) % 97 == 1;
    }

    /// <summary>The Luhn check that card numbers pass.</summary>
    public static bool PassesLuhn(string digits)
    {
        ArgumentNullException.ThrowIfNull(digits);
        if (digits.Length is < 13 or > 19 || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1)
            {
                d = d * 2 > 9 ? d * 2 - 9 : d * 2;
            }

            sum += d;
        }

        return sum % 10 == 0;
    }

    private static string Digits(string text) => string.Concat(text.Where(char.IsAsciiDigit));

    // Country letters (or the digits OCR reads for them), two check digits, then three to seven groups of four letters or digits.
    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z0O1I]{2}\d{2}(?: [A-Z0-9]{4}){3,7}(?: [A-Z0-9]{1,3})?(?![A-Za-z0-9])")]
    private static partial Regex GroupedIbanShape();

    [GeneratedRegex(@"(?<![\d])\d{13}(?![\d])")]
    private static partial Regex CnpShape();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Za-z]{2}\d{2}(?: ?[A-Za-z0-9]){11,30}(?![A-Za-z0-9])")]
    private static partial Regex IbanShape();

    // As cards are written: 15 to 19 digits together, groups of four (4-4-4-1..7), or 4-6-5 / 4-6-4. Not single digits with spaces, as in a calendar row.
    [GeneratedRegex(@"(?<![\d-])(?:\d{15,19}|\d{4}(?:[ -]\d{4}){2}[ -]\d{1,7}|\d{4}[ -]\d{6}[ -]\d{4,5})(?![\d-])")]
    private static partial Regex CardShape();
}
