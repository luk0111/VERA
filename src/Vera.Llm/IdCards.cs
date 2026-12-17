using System.Text;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Llm;

/// <summary>
/// What is private on an ID card or a passport page shown on the screen (#31): everything that isn't printed on every such card. The title and the labels stay,
/// so a model still knows what it looks at; the photo, the signature and the person's details don't. When in doubt the whole card is private.
/// </summary>
internal static partial class IdCards
{
    // Fewer labels than this and VERA can't tell what is where on the card.
    private const int FewestLabels = 3;

    // Pixels left free between a label and the box under it: a box reaches 3 past what it covers.
    private const int Gap = 4;

    // How much of the face's size the photo around it has: hair, shoulders, background.
    private const double PhotoBeside = 0.45;
    private const double PhotoAbove = 0.6;
    private const double PhotoBelow = 0.8;

    // In heights of the label: a value is bigger print than its label, and a signature is bigger still.
    private const double ValueHeight = 2.2;
    private const double SignatureHeight = 6;

    // Printed on Romanian and other European cards, without diacritics. Not "romana" or "tara": those are first names too.
    private static readonly HashSet<string> PrintedWords =
    [
        .. ("romania roumanie carte de identitate identity card cards identite d ident uniunea europeana european union nume surname name nom last prenume prenom given names first"
            + " sex sexe cetatenie cetatenia nationality nationalite data nasterii naissance date of birth place loc locul lieu cnp pin nr no document expirarii expirare expiry expiration"
            + " valabilitate valabil validity valid validite until semnatura titularului titular holder holders s signature du titulaire seria series domiciliu domiciliul adresa adresse address"
            + " emisa emis de delivree par issued by issuing issue authority autoritatea autoritate autorite emitenta emiterii pasaport passport passeport type tip permis conducere driving licence"
            + " license driver specimen personal number numar numarul ro").Split(' '),
    ];

    // The long ones of a card's title. No name is a letter or two away from them, so these are known in capitals too.
    private static readonly string[] TitleWords = ["identitate", "identity", "passport", "pasaport", "roumanie", "conducere"];

    /// <summary>
    /// The cards the picture finder didn't give: one that fills the window, or any card on Windows, whose finder knows only faces. The words on a card say it is one.
    /// </summary>
    /// <param name="found">The cards known already.</param>
    public static IReadOnlyList<ScreenRect> KnownByWords(IReadOnlyList<ScreenText> texts, IReadOnlyList<ScreenRect> faces, IReadOnlyList<ScreenRect> found)
    {
        var lines = texts.Where(t => !found.Any(card => Contains(card, t.Bounds))).ToList();
        var labels = lines.Where(IsLabel).ToList();
        if (!IsUnderstood(labels) || lines.Find(l => Title().IsMatch(WithoutAccents(l.Text))) is not { } title)
        {
            return [];
        }

        var (top, bottom) = (title.Bounds.Y, labels.Max(l => l.Bounds.Y + l.Bounds.Height));
        var parts = labels.Append(title).Select(l => l.Bounds).Concat(faces.Where(f => f.Y + f.Height > top && f.Y < bottom)).ToList();

        // Values reach past their labels, and the signature is under the last one.
        var edge = labels.Max(l => l.Bounds.Height) * (int)SignatureHeight;
        var (x, y) = (parts.Min(p => p.X) - edge, Math.Min(top, parts.Min(p => p.Y)) - Gap);
        return [new ScreenRect(x, y, parts.Max(p => p.X + p.Width) + edge - x, parts.Max(p => p.Y + p.Height) + edge - y)];
    }

    /// <summary>The private parts of the card at <paramref name="card"/>, each with the word for its box; the card itself when VERA can't make out what is where.</summary>
    /// <param name="byWords">From <see cref="KnownByWords"/>: its edges are a guess and it may have no photo, so it is never covered whole.</param>
    public static IReadOnlyList<(ScreenRect Area, string Label)> Parts(ScreenRect card, IEnumerable<ScreenRect> faces, IReadOnlyList<ScreenText> texts, bool byWords = false)
    {
        var lines = On(card, texts);
        var portraits = faces.Where(f => Contains(card, f)).ToList();
        if (!byWords && (portraits.Count == 0 || !IsUnderstood(lines)))
        {
            return [(card, Document)];
        }

        var parts = new List<(ScreenRect, string)>();
        parts.AddRange(portraits.Select(f => (PhotoAround(f, card, lines), Face)));
        parts.AddRange(lines.SelectMany(l => Details(l)).Select(area => (area, PersonalData.Hidden)));

        // The place of each value too, whether or not something was read there: text recognition misses single letters and pale print, and all handwriting.
        foreach (var label in lines.Where(IsLabel))
        {
            var signature = SignatureLabel().IsMatch(WithoutAccents(label.Text));
            if (PlaceUnder(label.Bounds, card, lines, signature ? SignatureHeight : ValueHeight) is { } place)
            {
                parts.Add((place, signature ? Signature : PersonalData.Hidden));
            }
        }

        return Untangled(parts, [.. lines.Where(l => IsPrinted(l.Text)).Select(l => l.Bounds)]);
    }

    // One box for parts whose boxes would lie on each other, such as two given names under each other, unless it would hide a label.
    private static List<(ScreenRect Area, string Label)> Untangled(List<(ScreenRect Area, string Label)> parts, List<ScreenRect> printed)
    {
        var boxes = new List<(ScreenRect Area, string Label)>();
        foreach (var part in parts)
        {
            var box = part;
            for (var i = 0; i < boxes.Count; i++)
            {
                var both = Union(boxes[i].Area, box.Area);
                if (boxes[i].Label == box.Label && Meet(boxes[i].Area, box.Area, 2 * (Gap - 1)) && !printed.Exists(p => Meet(p, both, 0) && !Meet(p, boxes[i].Area, 0) && !Meet(p, box.Area, 0)))
                {
                    // The bigger box can meet one that was passed already.
                    box = box with { Area = both };
                    boxes.RemoveAt(i);
                    i = -1;
                }
            }

            boxes.Add(box);
        }

        return boxes;

        static bool Meet(ScreenRect a, ScreenRect b, int near) =>
            a.X < b.X + b.Width + near && b.X < a.X + a.Width + near && a.Y < b.Y + b.Height + near && b.Y < a.Y + a.Height + near;

        static ScreenRect Union(ScreenRect a, ScreenRect b)
        {
            var (x, y) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
            return new ScreenRect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
        }
    }

    /// <summary>The lines on the card that say something about its owner: all of them when VERA can't make the card out.</summary>
    public static IEnumerable<ScreenText> PrivateLines(ScreenRect card, IReadOnlyList<ScreenText> texts)
    {
        var lines = On(card, texts);
        return IsUnderstood(lines) ? lines.Where(l => !IsPrinted(l.Text)) : lines;
    }

    /// <summary>The words of a line that aren't printed on every card, or the whole line when the reader didn't place its words.</summary>
    /// <param name="labels">Where a label was read well before: a word there is that label misread, unless it is a number.</param>
    public static IEnumerable<ScreenRect> Details(ScreenText line, IReadOnlyList<ScreenRect>? labels = null)
    {
        if (IsPrinted(line.Text))
        {
            return [];
        }

        var details = DetailsIn(line.Text);
        return line.Words is { Count: > 0 } words && details.All(d => words.Any(w => Overlaps(w, d)))
            ? words.Where(w => details.Any(d => Overlaps(w, d)) && !IsLabelAgain(line.Text.Substring(w.Start, w.Length), w.Bounds)).Select(w => w.Bounds)
            : IsLabelAgain(line.Text, line.Bounds) ? [] : [line.Bounds];

        // One digit is a letter or a slash misread.
        bool IsLabelAgain(string text, ScreenRect place) => labels is not null && text.Count(char.IsDigit) < 2 && labels.Any(label => Contains(label, place));

        static bool Overlaps(TextPiece word, Match detail) => word.Start < detail.Index + detail.Length && detail.Index < word.Start + word.Length;
    }

    public static bool Contains(ScreenRect outer, ScreenRect inner)
    {
        var (x, y) = (inner.X + (inner.Width / 2), inner.Y + (inner.Height / 2));
        return x >= outer.X && x < outer.X + outer.Width && y >= outer.Y && y < outer.Y + outer.Height;
    }

    public const string Document = "[document]";
    public const string Face = "[face]";
    private const string Signature = "[signature]";

    private static List<ScreenText> On(ScreenRect card, IReadOnlyList<ScreenText> texts) => [.. texts.Where(t => Contains(card, t.Bounds))];

    // Enough labels, and the signature's among them: it isn't text, so only its label says where it is. An old Romanian card has none, but a series.
    private static bool IsUnderstood(List<ScreenText> lines)
    {
        var printed = string.Join('\n', lines.Select(l => WithoutAccents(l.Text)));
        return LabelWords().Matches(printed).Select(m => m.Groups.Values.Skip(1).First(g => g.Success).Name).Distinct().Count() >= FewestLabels
            && (SignatureLabel().IsMatch(printed) || SeriesLabel().IsMatch(printed));
    }

    private static bool IsPrinted(string text) => DetailsIn(text).Count == 0;

    private static bool IsLabel(ScreenText line) =>
        LabelWords().IsMatch(WithoutAccents(line.Text)) || SignatureLabel().IsMatch(WithoutAccents(line.Text));

    private static List<Match> DetailsIn(string text)
    {
        var tokens = Token().Matches(WithoutAccents(text)).ToList();

        // The country's letters on the flag ("*RO"), and one digit, which says nothing about anyone.
        if (tokens is [var only] && (CountryLetters().IsMatch(only.Value) || (only.Length == 1 && char.IsDigit(only.Value[0]))))
        {
            return [];
        }

        var known = tokens.Any(t => t.Length >= 3 && PrintedWords.Contains(t.Value.ToLowerInvariant()));
        var cnp = tokens.Any(t => string.Equals(t.Value, "cnp", StringComparison.OrdinalIgnoreCase));
        return [.. tokens.Where(t => !PrintedWords.Contains(t.Value.ToLowerInvariant()) && !IsMisreadTitle(t.Value) && !(known && IsMisread(t.Value)) && !(cnp && IsMisreadPin(t.Value)))];
    }

    // "Cetafenie" in a line with another printed word, or a word cut off, its last letter often misread ("signatt"). Never in capitals: names are printed so, and one can be a letter away from a label.
    private static bool IsMisread(string word) =>
        word.Length >= 6 && word.Any(char.IsLower)
        && PrintedWords.Any(p => (p.Length >= 6 && Math.Abs(p.Length - word.Length) <= 2 && Distance(p, word.ToLowerInvariant()) <= 2) || p.StartsWith(word.Length > 6 ? word[..^1] : word, StringComparison.OrdinalIgnoreCase));

    private static bool IsMisreadTitle(string word) => word.Length >= 7 && TitleWords.Any(t => Distance(t, word.ToLowerInvariant()) <= 2);

    // "CNP / P/N". The number itself has no letters.
    private static bool IsMisreadPin(string word) => word.Length <= 3 && word.Any(char.IsLetter);

    // Text recognition puts accents of any language on a letter: "IDENTITATÈ". The places of the letters stay the same.
    private static string WithoutAccents(string text) => string.Concat(PrivateLabels.Plain(text).Select(c => c.ToString().Normalize(NormalizationForm.FormD)[0]));

    private static ScreenRect PhotoAround(ScreenRect face, ScreenRect card, List<ScreenText> lines)
    {
        var top = Math.Max(card.Y, face.Y - (int)(face.Height * PhotoAbove));
        var bottom = Math.Min(card.Y + card.Height, face.Y + face.Height + (int)(face.Height * PhotoBelow));
        var left = Math.Max(card.X, face.X - (int)(face.Width * PhotoBeside));

        // Up to the print beside the photo, but never less than the face.
        var beside = lines.Where(l => l.Bounds.X >= face.X + face.Width && l.Bounds.Y < bottom && l.Bounds.Y + l.Bounds.Height > top).Select(l => l.Bounds.X - (2 * Gap));
        var right = Math.Max(face.X + face.Width, beside.Append(card.X + card.Width).Append(face.X + face.Width + (int)(face.Width * PhotoBeside)).Min());
        return new ScreenRect(left, top, right - left, bottom - top);
    }

    private static ScreenRect? PlaceUnder(ScreenRect label, ScreenRect card, List<ScreenText> lines, double heights)
    {
        var top = label.Y + label.Height + Gap;
        var next = lines
            .Where(l => IsPrinted(l.Text) && l.Bounds.Y >= label.Y + label.Height && l.Bounds.X < label.X + label.Width && label.X < l.Bounds.X + l.Bounds.Width)
            .Select(l => l.Bounds.Y - Gap);
        var bottom = next.Append(card.Y + card.Height).Append(top + (int)(label.Height * heights)).Min();

        // What was read right under the label is the value: its place ends there, not on the next line.
        var under = lines
            .Where(l => !IsPrinted(l.Text) && l.Bounds.Y >= label.Y + (label.Height / 2) && l.Bounds.Y <= top + (label.Height / 2)
                && l.Bounds.X < label.X + label.Width && label.X < l.Bounds.X + l.Bounds.Width)
            .Select(l => l.Bounds.Y + l.Bounds.Height).ToList();
        if (heights < SignatureHeight && under.Count > 0)
        {
            bottom = Math.Min(bottom, under.Max());
        }
        else if (heights < SignatureHeight)
        {
            // Nothing was read there, so nothing says where the value begins: rather a bit of the label covered than the top of a letter left.
            top = label.Y + label.Height;
        }

        // Right under it is another label: the value is beside this one, and is read there or not at all.
        return bottom - top < label.Height / 2 ? null : new ScreenRect(label.X, top, label.Width, bottom - top);
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var (diagonal, left) = (row[0], i);
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                left = Math.Min(Math.Min(left, row[j]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                (diagonal, row[j]) = (row[j], left);
            }
        }

        return row[^1];
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex Token();

    // One group a kind, so "Nume /Surname" counts once.
    [GeneratedRegex(@"\b(?:(?<surname>nume|surname|nom|last\s+name)|(?<given>prenume|prenom|given|first\s+name)|(?<birth>nasterii|birth|naissance)|(?<id>cnp)|(?<nationality>cetatenie|cetatenia|nationality|nationalite)"
        + @"|(?<number>document\s+no|nr\.?\s+document|passport\s+no)|(?<expiry>expirarii|expiry|valabilitate|validity)|(?<sex>sexe?)|(?<address>domiciliul?|address)|(?<issuer>emisa|issued|authority))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LabelWords();

    [GeneratedRegex(@"\b(?:semnatura|signature)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SignatureLabel();

    [GeneratedRegex(@"\b(?:carte\s+de\s+identitate|identity\s+card|carte\s+d.identite|passport|pasaport|passeport|permis\s+de\s+conducere|driving\s+licen[cs]e)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Title();

    [GeneratedRegex(@"^[A-Z]?RO$")]
    private static partial Regex CountryLetters();

    [GeneratedRegex(@"\bseria\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeriesLabel();
}
