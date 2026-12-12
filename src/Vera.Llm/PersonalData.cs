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
    public const string Email = "[email]";
    public const string Phone = "[phone]";
    public const string CardNumber = "[card number]";
    public const string Iban = "[IBAN]";
    public const string Code = "[code]";
    public const string Hidden = "[hidden]";
    public const string Password = "[password]";

    /// <summary>
    /// Hides personal data inside the app's data blocks of <paramref name="message"/>: <c>&lt;app&gt;</c> (chat), <c>&lt;run&gt;</c> (how a run of steps went, in the chat) and <c>&lt;elements&gt;</c> (Find, steps, the agent).
    /// Text outside them is left as it is: VERA's own instructions, and what the tester typed on purpose.
    /// </summary>
    /// <param name="send">Kinds the tester chose to send as they are; null sends none.</param>
    public static string HideInAppData(string message, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(hideWords);
        return DataBlock().Replace(message, m =>
            m.Groups["open"].Value + HideInJson(m.Groups["json"].Value, hideWords, send) + m.Groups["close"].Value);
    }

    /// <summary>Hides emails, phone and card numbers, codes and the words on <paramref name="hideWords"/> anywhere in <paramref name="text"/>.</summary>
    /// <param name="send">Kinds the tester chose to send as they are; null sends none.</param>
    public static string Hide(string text, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(hideWords);

        // A hide word inside an email is found on its own too: when the email is hidden whole, the word inside it goes with it.
        var hiding = Find(text, hideWords).Where(m => !Sends(send, m.Kind)).ToList();
        hiding = [.. hiding.Where((m, i) => !hiding.Where((o, j) => j != i && Contains(o.Span, m.Span) && (o.Span != m.Span || j < i)).Any())];

        var hidden = text;
        foreach (var (span, label, _) in hiding.OrderByDescending(m => m.Span.Start))
        {
            hidden = string.Concat(hidden.AsSpan(0, span.Start), label, hidden.AsSpan(span.Start + span.Length));
        }

        return hidden;
    }

    /// <summary>
    /// Where the private parts of <paramref name="text"/> are, left to right: what <see cref="Hide"/> hides, and placeholders already in it
    /// (text reading puts one where a login value or a code was). A picture covers only these, not the words around them (#31).
    /// </summary>
    /// <param name="send">Kinds the tester chose to send as they are; null sends none.</param>
    public static IReadOnlyList<TextSpan> Spans(string text, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(hideWords);
        return [.. All(text, hideWords).Where(m => !Sends(send, m.Kind)).Select(m => m.Span).Distinct().OrderBy(s => s.Start)];
    }

    /// <summary>The kinds of private things in <paramref name="text"/>, placeholders included, to tell the tester what VERA found.</summary>
    public static IReadOnlySet<PrivateKind> Kinds(string text, IReadOnlyCollection<string> hideWords)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(hideWords);
        return All(text, hideWords).Select(m => m.Kind).ToHashSet();
    }

    private static bool Sends(IReadOnlySet<PrivateKind>? send, PrivateKind kind) => send?.Contains(kind) == true;

    private static bool Contains(TextSpan outer, TextSpan inner) =>
        outer.Start <= inner.Start && inner.Start + inner.Length <= outer.Start + outer.Length;

    // What the rules find, and the placeholders VERA already put in the text.
    private static IEnumerable<(TextSpan Span, PrivateKind Kind)> All(string text, IReadOnlyCollection<string> hideWords) =>
        Find(text, hideWords).Select(m => (m.Span, m.Kind))
            .Concat(Placeholder().Matches(text).Select(m => (new TextSpan(m.Index, m.Length), PlaceholderKinds[m.Value])));

    private static readonly Dictionary<string, PrivateKind> PlaceholderKinds = new(StringComparer.Ordinal)
    {
        [Email] = PrivateKind.Email,
        [Phone] = PrivateKind.Phone,
        [CardNumber] = PrivateKind.CardNumber,
        [Iban] = PrivateKind.Iban,
        [Code] = PrivateKind.Code,
        [Hidden] = PrivateKind.LoginValue,
        [Password] = PrivateKind.Password,
    };

    /// <summary>One rule after another, as people would read the text; each found part is blanked out so a later rule can't find a piece of it.</summary>
    private static List<(TextSpan Span, string Label, PrivateKind Kind)> Find(string text, IReadOnlyCollection<string> hideWords)
    {
        var found = new List<(TextSpan, string, PrivateKind)>();
        var work = text.ToCharArray();

        void Apply(Regex rule, string label, PrivateKind kind, string? keep = null)
        {
            foreach (Match m in rule.Matches(new string(work)))
            {
                var start = keep is null ? m.Index : m.Groups[keep].Index + m.Groups[keep].Length;
                var length = m.Index + m.Length - start;
                if (length <= 0)
                {
                    continue;
                }

                found.Add((new TextSpan(start, length), label, kind));
                Array.Fill(work, Blank, start, length);
            }
        }

        // Checked before anything is found, so a found part doesn't count as a code word.
        var mentionsCode = CodeWord().IsMatch(text);
        var mentionsIban = IbanWord().IsMatch(text);

        // Longest shapes first, so a card number isn't cut up into a phone number and a code.
        Apply(StatedPassword(), Password, PrivateKind.Password, keep: "says");
        Apply(EmailShape(), Email, PrivateKind.Email);
        Apply(IbanShape(), Iban, PrivateKind.Iban);

        // "iban 347828428": an account number without the IBAN shape, said to be one.
        if (mentionsIban)
        {
            Apply(AccountNumber(), Iban, PrivateKind.Iban);
        }

        Apply(CardShape(), CardNumber, PrivateKind.CardNumber);
        Apply(PhoneShape(), Phone, PrivateKind.Phone);
        Apply(CodeShape(), Code, PrivateKind.Code);

        // Shorter codes look like years or prices, so they are hidden only next to a word that says they are a code.
        if (mentionsCode)
        {
            Apply(SplitCodeShape(), Code, PrivateKind.Code);
            Apply(ShortCodeShape(), Code, PrivateKind.Code);
        }

        var shapes = found.ToList();
        foreach (var word in hideWords.Where(w => !string.IsNullOrWhiteSpace(w)))
        {
            // OCR can put a space inside a word ("janed 123"), so one is allowed between any two letters.
            var letters = string.Join(" ?", word.Where(c => !char.IsWhiteSpace(c)).Select(c => Regex.Escape(c.ToString())));
            var rule = new Regex($@"(?<!\w){letters}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

            // Inside what another rule found, e.g. "alex" in alex.croitoru@gmail.com: still hidden when the tester sends emails.
            foreach (var (span, _, _) in shapes)
            {
                foreach (Match m in rule.Matches(text.Substring(span.Start, span.Length)))
                {
                    found.Add((new TextSpan(span.Start + m.Index, m.Length), Hidden, PrivateKind.HideWord));
                }
            }

            Apply(rule, Hidden, PrivateKind.HideWord);
        }

        return found;
    }

    // Takes a found part's place while the other rules run: not a letter, digit or space, so no rule matches it or across it.
    private const char Blank = '\u25A0';

    // The blocks hold JSON. Walking it keeps it valid and lets the value of a login field be hidden as a whole.
    private static string HideInJson(string json, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return Hide(json, hideWords, send);
        }

        if (root is null)
        {
            return json;
        }

        Walk(root, hideWords, send);
        return root.ToJsonString();
    }

    private static void Walk(JsonNode node, IReadOnlyCollection<string> hideWords, IReadOnlySet<PrivateKind>? send)
    {
        switch (node)
        {
            case JsonObject obj:
                // What is typed in a field named like "Username" is the user's name, whatever its shape.
                if (obj["name"] is JsonValue name && name.TryGetValue<string>(out var label) && (LoginField().IsMatch(label) || PasswordWords.Mentions(label))
                    && obj["value"] is JsonValue value && value.TryGetValue<string>(out var typed) && typed.Length > 0
                    && !(Sends(send, PrivateKind.LoginValue) && !PasswordWords.Mentions(label)))
                {
                    obj["value"] = Hidden;
                }

                foreach (var (key, child) in obj.ToList())
                {
                    if (child is JsonValue text && text.TryGetValue<string>(out var s))
                    {
                        obj[key] = Hide(s, hideWords, send);
                    }
                    else if (child is not null)
                    {
                        Walk(child, hideWords, send);
                    }
                }

                break;

            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue text && text.TryGetValue<string>(out var s))
                    {
                        array[i] = Hide(s, hideWords, send);
                    }
                    else if (array[i] is { } child)
                    {
                        Walk(child, hideWords, send);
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
    private static partial Regex EmailShape();

    // A bank account number (#143): two capital letters, two check digits, then letters and digits, whole or in groups of four,
    // e.g. RO49 AAAA 1B31 0075 9384 0000. At least one more digit after the check digits, so "RC12 BETA TEST" isn't one.
    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?=[A-Z0-9 ]*\d)(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?(?![A-Za-z0-9])")]
    private static partial Regex IbanShape();

    // 13 to 19 digits, optionally in groups split by spaces or dashes.
    [GeneratedRegex(@"(?<![\d-])(?:\d[ -]?){12,18}\d(?![\d-])")]
    private static partial Regex CardShape();

    // International numbers start with +; national ones with 0 and have 9 or 10 digits. Dates such as 2026-11-11 match neither.
    [GeneratedRegex(@"(?<![\w+])(?:\+\d{1,3}[ -]?\(?\d{1,4}\)?(?:[ -]?\d{2,4}){2,4}|0\d{2,3}[ -]?\d{3}[ -]?\d{3,4})(?!\d)")]
    private static partial Regex PhoneShape();

    // Verification codes: 6 to 8 digits on their own.
    [GeneratedRegex(@"(?<![\w.,-])\d{6,8}(?![\w.,-])")]
    private static partial Regex CodeShape();

    // "Your new password is Summer2026!", "Parola: …".
    [GeneratedRegex(@"(?<says>\b(?:pass\s?word|pass\s?code|parola|parol[ăa]|PIN)\b[^.:=\n]{0,20}?(?:\s(?:is|este|e)\s*:?|[:=])\s*)\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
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
    [GeneratedRegex(@"\[(email|phone|card number|IBAN|code|hidden|password)\]")]
    private static partial Regex Placeholder();

    // English and Romanian, the languages the team's apps and mail use.
    [GeneratedRegex(@"\b(code|codes|cod|codul|otp|pin|passcode|verification|verify|verificare|confirmation|confirmare|2fa|one-time|security\s+code)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CodeWord();

    [GeneratedRegex(@"\b(user\s*name|username|user|login|log\s*in|e-?mail|account|account\s*name)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginField();
}
