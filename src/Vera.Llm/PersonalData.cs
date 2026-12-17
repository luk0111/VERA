using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Llm;

/// <summary>
/// Hides personal data in the text VERA read from the app under test, before it goes to a model that doesn't run on this computer (#30).
/// It finds what has a fixed shape (email addresses, phone and card numbers, codes), the values of login fields, and the tester's own hide list.
/// Usernames have no shape, so they are hidden only when they are on the hide list or typed in a login field.
/// </summary>
public static partial class PersonalData
{
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new() { Encoder = ModelJson.Encoder };

    public const string Email = "[email]";
    public const string Phone = "[phone]";
    public const string CardNumber = "[card number]";
    public const string Iban = "[IBAN]";
    public const string Code = "[code]";
    public const string Hidden = "[hidden]";
    public const string Password = "[password]";
    public const string Id = "[ID]";

    /// <summary>
    /// Hides personal data inside the app's data blocks of <paramref name="message"/>: <c>&lt;app&gt;</c> (chat), <c>&lt;run&gt;</c> (how a run of steps went, in the chat) and <c>&lt;elements&gt;</c> (Find, steps, the agent).
    /// Text outside them is left as it is: VERA's own instructions, and what the tester typed on purpose.
    /// </summary>
    public static string HideInAppData(string message, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(hideWords);
        return DataBlock().Replace(message, m =>
            m.Groups["open"].Value + HideInJson(m.Groups["json"].Value, hideWords) + m.Groups["close"].Value);
    }

    /// <summary>Hides emails, phone and card numbers, codes and the words on <paramref name="hideWords"/> anywhere in <paramref name="text"/>.</summary>
    public static string Hide(string text, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(hideWords);

        var hidden = text;
        foreach (var (span, label) in Find(text, hideWords).OrderByDescending(m => m.Span.Start))
        {
            hidden = string.Concat(hidden.AsSpan(0, span.Start), label, hidden.AsSpan(span.Start + span.Length));
        }

        return hidden;
    }

    /// <summary>
    /// Where the private parts of <paramref name="text"/> are, left to right: what <see cref="Hide"/> hides, and placeholders already in it
    /// (text reading puts one where a login value or a code was). A picture covers only these, not the words around them (#31).
    /// </summary>
    public static IReadOnlyList<TextSpan> Spans(string text, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(hideWords);
        return [.. Parts(text, hideWords).Select(p => p.Span)];
    }

    /// <summary><see cref="Spans"/>, each with the word <see cref="Hide"/> puts in its place, e.g. <see cref="Email"/>.</summary>
    internal static IReadOnlyList<(TextSpan Span, string Label)> Parts(string text, IReadOnlyCollection<string> hideWords)
    {
        var placeholders = Placeholder().Matches(text).Select(m => (new TextSpan(m.Index, m.Length), m.Value));
        return [.. Find(text, hideWords).Concat(placeholders).Distinct().OrderBy(p => p.Item1.Start)];
    }

    /// <summary>One rule after another, as people would read the text; each found part is blanked out so a later rule can't find a piece of it.</summary>
    private static List<(TextSpan Span, string Label)> Find(string text, IReadOnlyCollection<string> hideWords)
    {
        var found = new List<(TextSpan, string)>();
        var work = PrivateLabels.Plain(text).ToCharArray();

        // What is hidden already isn't hidden again: "Address: [hidden]".
        foreach (Match m in Placeholder().Matches(text))
        {
            Array.Fill(work, Blank, m.Index, m.Length);
        }

        void Apply(Regex rule, string label, string? keep = null)
        {
            foreach (Match m in rule.Matches(new string(work)))
            {
                var start = keep is null ? m.Index : m.Groups[keep].Index + m.Groups[keep].Length;

                // What another rule found inside is left to it, so no two parts overlap.
                foreach (Match part in Unfound().Matches(new string(work, start, m.Index + m.Length - start)))
                {
                    found.Add((new TextSpan(start + part.Index, part.Length), label));
                    Array.Fill(work, Blank, start + part.Index, part.Length);
                }
            }
        }

        // Checked before anything is found, so a found part doesn't count as a code word.
        var mentionsCode = CodeWord().IsMatch(text);
        var mentionsIban = IbanWord().IsMatch(text);

        // Longest shapes first, so a card number isn't cut up into a phone number and a code.
        foreach (var (rule, label) in PrivateLabels.BeforeShapes)
        {
            Apply(rule, label, keep: "says");
        }

        Apply(StatedPassword(), Password, keep: "says");

        Apply(EmailShape(), Email);
        Apply(MisreadEmailShape(), Email);
        Apply(IbanShape(), Iban);
        Apply(MisreadIbanShape(), Iban);

        // "iban 347828428": an account number without the IBAN shape, said to be one.
        if (mentionsIban)
        {
            Apply(AccountNumber(), Iban);
        }

        Apply(CnpShape(), Id);
        Apply(CardShape(), CardNumber);
        Apply(DottedCardShape(), CardNumber);
        Apply(PhoneShape(), Phone);
        Apply(StatedPhone(), Phone, keep: "says");
        Apply(CodeShape(), Code);

        // Shorter codes look like years or prices, so they are hidden only next to a word that says they are a code.
        if (mentionsCode)
        {
            Apply(SplitCodeShape(), Code);
            Apply(ShortCodeShape(), Code);
        }

        foreach (var (rule, label) in PrivateLabels.AfterShapes(hideWords))
        {
            Apply(rule, label, keep: "says");
        }

        foreach (var word in hideWords.Where(w => !string.IsNullOrWhiteSpace(w)))
        {
            // OCR can put a space inside a word ("janed 123"), so one is allowed between any two letters.
            var letters = string.Join(" ?", PrivateLabels.Plain(word).Where(c => !char.IsWhiteSpace(c)).Select(c => Regex.Escape(c.ToString())));
            Apply(new Regex($@"(?<!\w){letters}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Hidden);
        }

        return found;
    }

    // Takes a found part's place while the other rules run: not a letter, digit or space, so no rule matches it or across it.
    private const char Blank = '\u25A0';

    // The blocks hold JSON. Walking it keeps it valid and lets the value of a login field be hidden as a whole.
    private static string HideInJson(string json, IReadOnlyCollection<string> hideWords)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return Hide(json, hideWords);
        }

        if (root is null)
        {
            return json;
        }

        Walk(root, hideWords);
        return root.ToJsonString(JsonOptions);
    }

    private static void Walk(JsonNode node, IReadOnlyCollection<string> hideWords)
    {
        switch (node)
        {
            case JsonObject obj:
                // What is typed in a field named like "Username" is the user's name, whatever its shape. The same for "CVV" or "Delivery address".
                if (obj["name"] is JsonValue name && name.TryGetValue<string>(out var label) && (LoginField().IsMatch(label) || PasswordWords.Mentions(label) || PrivateLabels.Alone(label, hideWords) is not null)
                    && obj["value"] is JsonValue value && value.TryGetValue<string>(out var typed) && typed.Length > 0
                    // A label read off the screen is listed with its text as name and value.
                    && !string.Equals(typed, label, StringComparison.Ordinal))
                {
                    obj["value"] = Hidden;
                }

                foreach (var (key, child) in obj.ToList())
                {
                    if (child is JsonValue text && text.TryGetValue<string>(out var s))
                    {
                        obj[key] = Hide(s, hideWords);
                    }
                    else if (child is not null)
                    {
                        Walk(child, hideWords);
                    }
                }

                break;

            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue text && text.TryGetValue<string>(out var s))
                    {
                        array[i] = Hide(s, hideWords);
                    }
                    else if (array[i] is { } child)
                    {
                        Walk(child, hideWords);
                    }
                }

                break;
        }
    }

    // Only a tag followed by JSON: VERA's instructions mention "<app>" in plain text too.
    [GeneratedRegex(@"(?<open><(?<tag>app|elements|run)>\s*)(?<json>\{.*?\})(?<close>\s*</\k<tag>>)", RegexOptions.Singleline)]
    private static partial Regex DataBlock();

    // OCR can add a space around the @ or a dot, and long text is cut with "…" in the middle of an address.
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+ ?@ ?[A-Za-z0-9-]+(?:(?:\.| \.|\. (?=[a-z]))[A-Za-z0-9-]+)+|[A-Za-z0-9._%+-]+ ?@ ?[A-Za-z0-9.-]*(?:…|\.\.\.)")]
    internal static partial Regex EmailShape();

    // Text recognition reads "@" as another sign at times: "ana ¿example.com". "Shop © example.com" isn't an address, so "©" only without spaces.
    [GeneratedRegex(@"[A-Za-z0-9._%+-]+(?: ?[‚,]?[¿¡¢¤§°] ?|[©®])[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)*\.[A-Za-z]{2,}")]
    private static partial Regex MisreadEmailShape();

    // A bank account number (#143): two capital letters, two check digits, then letters and digits, whole or in groups of four,
    // e.g. RO49 AAAA 1B31 0075 9384 0000. At least one more digit after the check digits, so "RC12 BETA TEST" isn't one.
    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?=[A-Z0-9 ]*\d)(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?(?![A-Za-z0-9])")]
    private static partial Regex IbanShape();

    // The same in groups of four, where text recognition read a letter of the country as a digit or the other way round: "R049 AAAA …".
    [GeneratedRegex(@"(?<![A-Za-z0-9])(?=[01]?[A-Z])[A-Z01]{2}[\dOIB]{2}(?=[A-Z0-9 ]*\d)(?: [A-Z0-9]{4}){3,7}(?: [A-Z0-9]{1,3})?(?![A-Za-z0-9])")]
    private static partial Regex MisreadIbanShape();

    // Between parts already found, without the spaces at the ends.
    [GeneratedRegex(@"[^\s\u25A0](?:[^\u25A0]*[^\s\u25A0])?")]
    private static partial Regex Unfound();

    // A Romanian personal number: 13 digits, the 2nd to 7th a date of birth. One that starts with 4 is left to the cards: old 13-digit ones start so.
    [GeneratedRegex(@"(?<![\d-])[1-35-9]\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])\d{6}(?![\d-])")]
    private static partial Regex CnpShape();

    // 13 to 19 digits, optionally in groups split by spaces or dashes. Not a row of a calendar ("1 2 3 4 …").
    [GeneratedRegex(@"(?<![\d-])(?!(?:\d{1,2}[ -]){3})(?:\d[ -]?){12,18}\d(?![\d-])")]
    private static partial Regex CardShape();

    // "4111.1111.1111.1111". Groups of four, as an amount has groups of three.
    [GeneratedRegex(@"(?<![\d.])\d{4}(?:\.\d{4}){3}(?![\d.]\d)")]
    private static partial Regex DottedCardShape();

    // International numbers start with +; national ones with 0 and have 9 or 10 digits. Dates such as 2026-11-11 match neither.
    [GeneratedRegex(@"(?<![\w+])(?<!\d[.,])(?:\+\d{1,3}[ .-]?\(?\d{1,4}\)?(?:[ .-]?\d{2,4}){2,4}|(?:0\d{2,3}|\(0\d{1,3}\))[ .-]?\d{3}[ .-]?\d{3,4})(?!\d)")]
    internal static partial Regex PhoneShape();

    // "Nr telefon 08381239": without the word before it, a number this short is taken for a code. "Telefon 128 GB" is a product.
    [GeneratedRegex(@"(?<says>\b(?:tele)?(?:phone|fon(?:ul)?|mobile?|tel)\b\.?(?:\s+(?:number|no|nr)\b\.?)?\s*[:=]?\s*)\d{6,12}(?![\w.,-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StatedPhone();

    // Verification codes: 6 to 8 digits on their own.
    [GeneratedRegex(@"(?<![\w.,-])\d{6,8}(?![\w.,-])")]
    private static partial Regex CodeShape();

    // "Your new password is Summer2026!", "Parola: …".
    [GeneratedRegex(@"(?<says>\b(?:pass\s?word|pass\s?code|parola|parol[ăa]|PIN)\b[^.:=\n]{0,20}?(?:\s(?:is|este|e)\b\s*:?|[:=])\s*)(?!" + PrivateLabels.Message + @")\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StatedPassword();

    // "482 913" or "482-913". Used only when the same text has a code word.
    [GeneratedRegex(@"(?<![\w.,-])\d{3}[ -]\d{3}(?![\w.,-])")]
    private static partial Regex SplitCodeShape();

    // 4 or 5 digits on their own. Used only when the same text has a code word.
    [GeneratedRegex(@"(?<![\w.,:/-])\d{4,5}(?![\w.,:/-])")]
    private static partial Regex ShortCodeShape();

    // 6 or more digits, whole or in groups. Used only when the same text says "IBAN".
    [GeneratedRegex(@"(?<![\w-])\d(?:[ -]?\d){5,}(?![\w-])")]
    private static partial Regex AccountNumber();

    [GeneratedRegex(@"\biban\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IbanWord();

    // A placeholder VERA put in the text itself.
    [GeneratedRegex(@"\[(email|phone|card number|IBAN|ID|code|hidden|password)\]")]
    private static partial Regex Placeholder();

    // English and Romanian, the languages the team's apps and mail use.
    [GeneratedRegex(@"\b(code|codes|cod|codul|otp|pin|passcode|verification|verify|verificare|confirmation|confirmare|2fa|one-time|security\s+code)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeWord();

    [GeneratedRegex(@"\b(user\s*name|username|user|login|log\s*in|e-?mail|account|account\s*name)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginField();
}
