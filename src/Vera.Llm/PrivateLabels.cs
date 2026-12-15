using System.Text.RegularExpressions;

namespace Vera.Llm;

/// <summary>
/// Words that say the value after them is private (#31): "CNP: …", "Address: …", "AWB …", in English and Romanian, and the company's own (<see cref="HideWordCollection.Labels"/>).
/// The text must be <see cref="Plain"/> first, so "Adresă", "Adresa" and "Adresä" are one word.
/// </summary>
internal static partial class PrivateLabels
{
    private const string Ids =
        @"cnp|ssn|passport|pasaport|(?:serie\s+)?buletin|carte\s+de\s+identitate|id\s?card|id\s?number|driver'?s\s+licen[cs]e|permis\s+de\s+conducere";
    private const string Codes = @"cvv2?|cvc2?|otp|security\s+code|verification\s+code|cod(?:ul)?\s+de\s+(?:verificare|securitate)";
    private const string Cards = @"card\s+number|numar(?:ul)?\s+card(?:ului)?|nr\.?\s*card";
    private const string Accounts = @"[i1l]ban|account\s+number|numar(?:ul)?\s+cont(?:ului)?|nr\.?\s*cont|cont\s+bancar";
    private const string Tracking = @"awb|tracking\s+number|numar(?:ul)?\s+de\s+urmarire";
    private const string Passwords = @"pass\s?words?|pass\s?codes?|pass\s?phrases?|passwd|pwd|parol(?:a|e|ei|ele|elor)|mot\s+de\s+passe|contrasena|passwort|kennwort";
    private const string Texts = @"address|adresa|salary|salariu(?:l)?|token|secret|api\s*key|cheie\s+api|e-?mail";

    private const string Phones = @"phone|telefon|mobile?";
    private const string Dates = @"date\s+of\s+birth|data\s+nasterii";

    // The value follows at once or after ":", "-", "#".
    private const string Then = @")\b(?:-?ului|-?ul)?\s*[:=#.–-]*\s*)";

    // Ordinary words too ("Telefon 128 GB"), so only ":" or "=" makes them a label.
    private const string ThenColon = @")\s*[:=]\s*)";

    // A value with a digit: "1960101123456", "XV 123456", "123 45".
    private const string Number = @"(?:(?-i:[A-Z]{1,3})[ -]?)?\d[\dA-Za-z./-]*(?: \d[\dA-Za-z./-]*)*";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Rules for values that must be found before the shapes are: a CNP has as many digits as a card number.</summary>
    public static IEnumerable<(Regex Rule, string Label)> BeforeShapes =>
        [(PasswordValue(), PersonalData.Password), (IdValue(), PersonalData.Id), (CodeValue(), PersonalData.Code), (TrackingValue(), PersonalData.Hidden)];

    /// <summary>Rules for what the shapes left: the more exact label wins.</summary>
    public static IEnumerable<(Regex Rule, string Label)> AfterShapes(IReadOnlyCollection<string> hideWords) =>
    [
        (CardValue(), PersonalData.CardNumber), (AccountValue(), PersonalData.Iban), (PhoneValue(), PersonalData.Phone), (DateValue(), PersonalData.Hidden),
        (TextValue(), PersonalData.Hidden), .. Own(hideWords).Select(l => (OwnValue(l), PersonalData.Hidden)),
    ];

    /// <summary>When <paramref name="text"/> is only a label ("CNP:", "Address"), what its value is called and whether it must have a digit; null otherwise.</summary>
    public static (string Label, bool NeedsDigit)? Alone(string text, IReadOnlyCollection<string> hideWords)
    {
        var plain = Plain(text).Trim().TrimEnd(':', '=', '*', '-', ' ');
        return AnyId().IsMatch(plain) ? (PersonalData.Id, true)
            : AnyCode().IsMatch(plain) ? (PersonalData.Code, true)
            : AnyCard().IsMatch(plain) ? (PersonalData.CardNumber, true)
            : AnyAccount().IsMatch(plain) ? (PersonalData.Iban, true)
            : AnyOtherNumber().IsMatch(plain) ? (PersonalData.Hidden, true)
            : AnyPassword().IsMatch(plain) ? (PersonalData.Password, false)
            : AnyText().IsMatch(plain) || Own(hideWords).Any(l => string.Equals(l, plain, StringComparison.OrdinalIgnoreCase)) ? (PersonalData.Hidden, false)
            : null;
    }

    /// <summary>Without the marks on Romanian letters, and on those text recognition in another language reads for them. One letter for one, so places in the text stay.</summary>
    public static string Plain(string text) => string.Create(text.Length, text, static (plain, from) =>
    {
        for (var i = 0; i < plain.Length; i++)
        {
            plain[i] = from[i] switch
            {
                'ă' or 'â' or 'ä' or 'à' or 'á' or 'ã' or 'å' => 'a',
                'Ă' or 'Â' or 'Ä' or 'À' or 'Á' or 'Ã' or 'Å' => 'A',
                'î' or 'ï' or 'í' or 'ì' => 'i',
                'Î' or 'Ï' or 'Í' or 'Ì' => 'I',
                'ș' or 'ş' or 'š' => 's',
                'Ș' or 'Ş' or 'Š' => 'S',
                'ț' or 'ţ' => 't',
                'Ț' or 'Ţ' => 'T',
                'ñ' => 'n',
                var c => c,
            };
        }
    });

    private static IEnumerable<string> Own(IReadOnlyCollection<string> hideWords) =>
        hideWords is HideWordCollection { Labels: var labels } ? labels.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => Plain(l.Trim())) : [];

    private static Regex OwnValue(string label) =>
        new($@"(?<says>(?<!\w){Regex.Escape(label)}(?!\w)(?:\s*[:=]\s*(?=\S)|\s+(?=\S*\d)))[^\n]+", Options);

    [GeneratedRegex(@"(?<says>\b(?:" + Passwords + ThenColon + @"\S+", Options)]
    private static partial Regex PasswordValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Ids + Then + Number, Options)]
    private static partial Regex IdValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Codes + Then + Number, Options)]
    private static partial Regex CodeValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Tracking + Then + Number, Options)]
    private static partial Regex TrackingValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Cards + Then + Number, Options)]
    private static partial Regex CardValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Accounts + Then + Number, Options)]
    private static partial Regex AccountValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Phones + ThenColon + @"\+?" + Number, Options)]
    private static partial Regex PhoneValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Dates + ThenColon + @"[^\n]+", Options)]
    private static partial Regex DateValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Texts + ThenColon + @"[^\n]+", Options)]
    private static partial Regex TextValue();

    [GeneratedRegex("^(?:" + Ids + ")$", Options)]
    private static partial Regex AnyId();

    [GeneratedRegex("^(?:" + Codes + ")$", Options)]
    private static partial Regex AnyCode();

    [GeneratedRegex("^(?:" + Cards + ")$", Options)]
    private static partial Regex AnyCard();

    [GeneratedRegex("^(?:" + Accounts + ")$", Options)]
    private static partial Regex AnyAccount();

    [GeneratedRegex("^(?:" + Tracking + "|" + Phones + "|" + Dates + ")$", Options)]
    private static partial Regex AnyOtherNumber();

    [GeneratedRegex("^(?:" + Passwords + ")$", Options)]
    private static partial Regex AnyPassword();

    [GeneratedRegex("^(?:" + Texts + ")$", Options)]
    private static partial Regex AnyText();
}
