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
    private const string Texts = @"address|adresa|salary|salariu(?:l)?|token|secret|api\s*key|cheie\s+api";

    private const string Phones = @"phone|telefon|mobile?";
    private const string Dates = @"date\s+of\s+birth|data\s+nasterii";
    private const string Emails = @"e-?mail(?:\s+address)?|adresa\s+(?:de\s+)?e-?mail";
    private const string Salaries = @"salary|salariu(?:l)?";
    private const string Secrets = @"token|secret|api\s*key|cheie\s+api";
    private const string Users = @"user\s?name|(?:nume\s+(?:de\s+)?)?utilizator";

    // Words around a label that stands on its own: "Current password", "Delivery address", "Parola noua".
    private const string Before = "^(?:(?:enter|type|re-?enter|re-?type|repeat|confirm|your|the|current|new|old|delivery|billing|shipping|mailing|home|work|street|full|e-?mail"
        + @"|account|login|user|access|mobile|introdu(?:ceti)?|confirma(?:ti|re)?|repeta(?:ti)?)\s+){0,3}(?:";
    private const string After = @")(?:\s+(?:again|confirmation|nou[al]?|veche|curenta|actuala|ta|de\s+(?:livrare|facturare|domiciliu)))?(?:\s*\([^)]*\))?$";

    /// <summary>What an app says about a field, not what is in it: "invalid format", "this field is required", "must have at least 8 characters".</summary>
    internal const string Message = @"(?:(?:this|the|your|field|value|is|are|has|format|acest|camp(?:ul)?|valoarea|este|e)\s+){0,4}"
        + "(?:invalid[ae]?|required|must|should|cannot|can't|can\\s+not|expired|incorrect|at\\s+least|minimum|maximum|minim|maxim"
        + @"|not\s+(?:valid|found|set|correct|match\w*|allowed)|too\s+(?:short|long|weak|common|simple|easy|many|similar|old|small|big|large)|do(?:es)?\s*n[o']t\s+\w+|obligatori[ue]|necesar[ae]?|gresit[ae]?|incorect[ae]?|expirat[ae]?"
        + @"|lipseste|trebuie|prea\s+(?:scurt|lung|slab|simpl|comun|usoar|mult|mare|mic)\w*|nu\s+(?:este|e|poate|se|corespunde|coincid)"
        + @"|(?:missing|wrong|optional[ae]?|please)(?![^\n]*\d))(?=$|[\s.,!;)])";

    // Words of the app itself that stand where a value could: links and buttons beside a field, and the next field's label or a table's other headers.
    private const string AppWords = @"^(?:(?:show|hide|edit|change|copy|reset|reveal|forgot|save|cancel|submit|clear|search|close|help|arata|ascunde|modifica|schimba|copiaza|(?:ai\s+|ati\s+)?uitat"
        + @"|salveaza|anuleaza|trimite|cauta)(?:\s+[a-z ]+)?\??|log\s?in|sign\s?(?:in|up)|register|next|back|continue|ok|conectare|autentificare|inregistrare|inainte|inapoi|continua|ajutor"
        + "|(?:first|last|full)?\\s*name|surname|city|town|country|county|state|region|zip(?:\\s*code)?|post(?:al)?\\s*code|status|date|type|role|company|quantity|price|total|order|amount"
        + @"|actions?|options?|comments?|notes?|nume|prenume|oras|localitate|judet|tara|cod\s+postal|stare|data|tip|rol|firma|cantitate|pret|comanda|suma|actiuni|optiuni|observatii)\s*[:*]?$";

    // The value follows at once or after ":", "-", "#".
    private const string Then = @")\b(?:-?ului|-?ul)?\s*[:=#.–-]*\s*)";

    // Ordinary words too ("Telefon 128 GB"), so only ":" or "=" makes them a label.
    private const string ThenColon = @")\s*[:=]\s*)";

    // Letters and digits in one word, as in "anapop91" or "sk-abcdef12345": it needs no ":" after its label.
    private const string Mixed = @"(?=\S*\d)(?=\S*[a-z])\S{5,}";

    // A value with a digit: "1960101123456", "XV 123456", "123 45".
    private const string Number = @"(?:(?-i:[A-Z]{1,3})[ -]?)?\d[\dA-Za-z./-]*(?: \d[\dA-Za-z./-]*)*";

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>Rules for values that must be found before the shapes are: a CNP has as many digits as a card number.</summary>
    public static IEnumerable<(Regex Rule, string Label)> BeforeShapes =>
        [(PassphraseValue(), PersonalData.Password), (PasswordValue(), PersonalData.Password), (MixedPassword(), PersonalData.Password), (IdValue(), PersonalData.Id), (CodeValue(), PersonalData.Code), (TrackingValue(), PersonalData.Hidden)];

    /// <summary>Rules for what the shapes left: the more exact label wins.</summary>
    public static IEnumerable<(Regex Rule, string Label)> AfterShapes(IReadOnlyCollection<string> hideWords) =>
    [
        (CardValue(), PersonalData.CardNumber), (AccountValue(), PersonalData.Iban), (PhoneValue(), PersonalData.Phone), (DateValue(), PersonalData.Hidden),
        (DateAlone(), PersonalData.Hidden), (SalaryValue(), PersonalData.Hidden), (UserValue(), PersonalData.Hidden), (MixedValue(), PersonalData.Hidden), (AddressSentence(), PersonalData.Hidden),
        (EmailValue(), PersonalData.Hidden), (TextValue(), PersonalData.Hidden), .. Own(hideWords).Select(l => (OwnValue(l), PersonalData.Hidden)),
    ];

    /// <summary>What the value of a label looks like, to tell it from the app's own words near the label.</summary>
    public enum Shape
    {
        /// <summary>Has a digit: an ID, a card, a salary.</summary>
        Number,

        /// <summary>One word, or a few with a digit: a username, a token.</summary>
        Word,

        /// <summary>As <see cref="Word"/>, or several small words: "correct horse battery staple".</summary>
        Password,

        /// <summary>Any words: a pass phrase.</summary>
        Phrase,

        /// <summary>An address text recognition misread; a well read one is found by its own shape.</summary>
        Email,

        /// <summary>Any words, also on several lines: a postal address, and the values of the company's own labels.</summary>
        Text,
    }

    /// <summary>When <paramref name="text"/> is only a label ("CNP:", "Delivery address"), what its value is called and what it looks like; null otherwise.</summary>
    public static (string Label, Shape Shape)? Alone(string text, IReadOnlyCollection<string> hideWords)
    {
        var plain = Plain(text).Trim().TrimEnd(':', '=', '*', '-', ' ');
        return AnyId().IsMatch(plain) ? (PersonalData.Id, Shape.Number)
            : AnyCode().IsMatch(plain) || AnyPin().IsMatch(plain) ? (PersonalData.Code, Shape.Number)
            : AnyCard().IsMatch(plain) ? (PersonalData.CardNumber, Shape.Number)
            : AnyAccount().IsMatch(plain) ? (PersonalData.Iban, Shape.Number)
            : AnyOtherNumber().IsMatch(plain) ? (PersonalData.Hidden, Shape.Number)
            : AnyPassphrase().IsMatch(plain) ? (PersonalData.Password, Shape.Phrase)
            : AnyPassword().IsMatch(plain) && !Several().IsMatch(plain) && !AppWord().IsMatch(plain) && !IsMessage(plain) ? (PersonalData.Password, Shape.Password)
            : AnyWord().IsMatch(plain) ? (PersonalData.Hidden, Shape.Word)
            : AnyEmail().IsMatch(plain) ? (PersonalData.Hidden, Shape.Email)
            : AnyText().IsMatch(plain) || Own(hideWords).Any(l => string.Equals(l, plain, StringComparison.OrdinalIgnoreCase)) ? (PersonalData.Hidden, Shape.Text)
            : null;
    }

    // Longer text under a label is a sentence, not its value, unless it has a number, as an address does.
    private const int MaxValueLength = 40;

    /// <summary>Whether <paramref name="text"/>, near a label, can be a value of this <paramref name="shape"/> rather than a message, a link, a button or another label.</summary>
    public static bool CanBeValue(string text, Shape shape, bool sameRow)
    {
        var plain = Plain(text).Trim();
        if (plain.Length == 0 || IsMessage(plain) || (shape is not Shape.Number && AppWord().IsMatch(plain)))
        {
            return false;
        }

        var (digit, words) = (plain.Any(char.IsDigit), plain.Count(c => c == ' ') + 1);
        return (sameRow || digit || plain.Length <= MaxValueLength) && shape switch
        {
            Shape.Number => digit && (sameRow || plain.Length <= MaxValueLength),
            Shape.Word => words == 1 || (digit && words <= 3),
            Shape.Password => words == 1 || (digit && words <= 3) || SmallWords().IsMatch(plain),
            Shape.Email => words <= 3 && MisreadEmail().IsMatch(plain),
            _ => true,
        };
    }

    /// <summary>Whether <paramref name="text"/> is certain enough to be a value that nothing else near its label has to be one: it isn't only letters.</summary>
    public static bool IsSureValue(string text, Shape shape) => shape is not (Shape.Word or Shape.Password) || text.Any(c => !char.IsLetter(c) && c != ' ');

    /// <summary>Whether <paramref name="text"/> starts as a value with a number does, not as a sentence: "5000 lei", "XV 123456", but not "Pay 50 lei".</summary>
    public static bool StartsWithNumber(string text) => NumberFirst().IsMatch(text);

    /// <summary>What an app says about a field, such as "This field is required".</summary>
    public static bool IsMessage(string text) => MessageFirst().IsMatch(Plain(text));

    /// <summary>A line about a code, such as "Your verification code is": the code often stands alone on one of the next lines.</summary>
    public static bool MentionsCode(string text) => CodeWord().IsMatch(Plain(text));

    /// <summary>Only a number as long as a code: "482 913".</summary>
    public static bool IsBareCode(string text) => BareCode().IsMatch(text);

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

    [GeneratedRegex(@"(?<says>\b(?:" + Passwords + ThenColon + "(?!" + Message + @")(?:(?-i:[a-z0-9]+(?: [a-z0-9]+){1,7})(?=\s*(?:\n|$))|\S+)", Options)]
    private static partial Regex PasswordValue();

    // "Pass" only with a value like a password: a test report has "Pass: 12".
    [GeneratedRegex(@"(?<says>\b(?:(?:" + Passwords + @")\s+|pass\s*[:=]\s*))" + Mixed, Options)]
    private static partial Regex MixedPassword();

    [GeneratedRegex(@"(?<says>\b(?:" + Users + @"|user(?:\s?id)?" + ThenColon + "(?!" + Message + @")\S+", Options)]
    private static partial Regex UserValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Users + "|" + Secrets + @")\s+)" + Mixed, Options)]
    private static partial Regex MixedValue();

    // Not a year: "Salary 2026 report".
    [GeneratedRegex(@"(?<says>\b(?:" + Salaries + @")\s+)(?!(?:19|20)\d\d\b(?!\s*(?:lei|ron|eur|usd|gbp|[€$£])))[€$£]?\s?\d[\d.,]*(?: \d{3})*", Options)]
    private static partial Regex SalaryValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Dates + @")\s+)(?:\d{1,4}[./-]\d{1,2}[./-]\d{1,4}|\d{1,2}\s+[a-z]+\s+\d{4}|[a-z]+\s+\d{1,2},?\s+\d{4})", Options)]
    private static partial Regex DateAlone();

    // "Adresa mea este Strada Lalelelor 5", but not "This address is already in use".
    [GeneratedRegex(@"(?<says>\b(?:address|adresa)(?:\s+\w+){0,2}\s+(?:is|este|e)\b\s*:?\s*)(?=[^\n]*\d)(?!\s*" + Message + @")[^\n]+", Options)]
    private static partial Regex AddressSentence();

    [GeneratedRegex(@"(?<says>\b(?:pass\s?phrases?" + ThenColon + @"(?!\s*" + Message + @")[^\n]+", Options)]
    private static partial Regex PassphraseValue();

    // Only what still looks like an address: the well read ones are found by their shape, and "Email: sent" isn't one.
    [GeneratedRegex(@"(?<says>\b(?:" + Emails + ThenColon + @"(?=\S*(?:\w[@©®.]\w|[a-z]\d))\S+", Options)]
    private static partial Regex EmailValue();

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

    [GeneratedRegex(@"(?<says>\b(?:" + Dates + ThenColon + @"(?!\s*" + Message + @")[^\n]+", Options)]
    private static partial Regex DateValue();

    [GeneratedRegex(@"(?<says>\b(?:" + Texts + ThenColon + @"(?!\s*" + Message + @")[^\n]+", Options)]
    private static partial Regex TextValue();

    [GeneratedRegex(Before + Ids + After, Options)]
    private static partial Regex AnyId();

    [GeneratedRegex(Before + Codes + After, Options)]
    private static partial Regex AnyCode();

    [GeneratedRegex(Before + Cards + After, Options)]
    private static partial Regex AnyCard();

    [GeneratedRegex(Before + Accounts + After, Options)]
    private static partial Regex AnyAccount();

    [GeneratedRegex(Before + Tracking + "|" + Phones + "|" + Dates + "|" + Salaries + After, Options)]
    private static partial Regex AnyOtherNumber();

    // Any words before it ("Wi-Fi password"), also misread ones ("Confir new password"), and a sentence that ends where the password follows.
    [GeneratedRegex(@"^(?:(?:[\w-]+\s+){0,2}(?:" + Passwords + @")(?:\s+(?:again|confirmation|nou[al]?|veche|curenta|actuala|ta|wi-?fi|de\s+(?:acces|retea|wi-?fi)))?(?:\s*\([^)]*\))?"
        + @"|[^.!?\n]{0,30}\b(?:pass\s?word|parola)\b[^.!?\n]{0,15}\s(?:is|este|e))$", Options)]
    private static partial Regex AnyPassword();

    [GeneratedRegex(Before + Texts + After, Options)]
    private static partial Regex AnyText();

    [GeneratedRegex(Before + @"pass\s?phrase" + After, Options)]
    private static partial Regex AnyPassphrase();

    [GeneratedRegex(Before + Users + "|" + Secrets + After, Options)]
    private static partial Regex AnyWord();

    [GeneratedRegex(Before + Emails + After, Options)]
    private static partial Regex AnyEmail();

    // Only in capitals: "pin" is an ordinary word.
    [GeneratedRegex(@"^(?:(?:enter|your|new|current|card|cod(?:ul)?)\s+){0,2}(?-i:PIN)(?:\s+code)?$", Options)]
    private static partial Regex AnyPin();

    [GeneratedRegex(@"^(?-i:[a-z0-9]+(?: [a-z0-9]+){1,7})$", Options)]
    private static partial Regex SmallWords();

    [GeneratedRegex(@"\b(?:codes?|cod|codul|otp|verification|verificare|confirmation|confirmare|2fa)\b", Options)]
    private static partial Regex CodeWord();

    [GeneratedRegex(@"^\s*(?:\d[ -]?){3,7}\d\s*$")]
    private static partial Regex BareCode();

    // "Passwords" is a page or a menu, not a field.
    [GeneratedRegex(@"\b(?:pass\s?(?:words|codes|phrases)|parole(?:le|lor)?)\b", Options)]
    private static partial Regex Several();

    [GeneratedRegex("^" + Message, Options)]
    private static partial Regex MessageFirst();

    [GeneratedRegex(AppWords, Options)]
    private static partial Regex AppWord();

    [GeneratedRegex(@"\w ?[@©®] ?\w|\w\.\w|^\S*[a-z]\d\S*$", Options)]
    private static partial Regex MisreadEmail();

    [GeneratedRegex(@"^\W*(?:[A-Z]{1,3}[ -]?)?\d", RegexOptions.CultureInvariant)]
    private static partial Regex NumberFirst();
}
