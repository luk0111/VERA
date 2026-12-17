using System.Text.RegularExpressions;

using SkiaSharp;

using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Llm;

/// <summary>
/// Covers private things on the screenshot with black boxes that say what they cover, before it goes to a model that doesn't run on this computer (#31).
/// It goes by what VERA read in the window: password fields, what is typed in login fields, and (#142) the elements and lines of text
/// with personal data, by the same rules <see cref="PersonalData"/> hides them by in text, so the picture and the text match.
/// </summary>
public static partial class ScreenPrivacy
{
    // Screen pixels each box reaches past what it covers: text recognition's boxes hug the letters, and their edges showed.
    private const int Margin = 3;

    // How round the boxes are. Up to 3.4 margins, the rounding takes nothing off what is covered.
    private const int Corner = 6;

    // Screen pixels: a lower box has no room for its label, and a bigger label helps nobody.
    private const int MinLabelHeight = 10;
    private const int MaxLabelSize = 12;
    private const int MinLabelSize = 5;

    private static readonly SKColor Edge = new(0x55, 0x5B, 0x66);

    /// <summary>The screen with its screenshot covered; the same screen when nothing on it is private.</summary>
    /// <param name="hideWords">The tester's own words to hide, as for <see cref="PersonalData.Hide"/>.</param>
    public static ScreenState Cover(ScreenState screen, IReadOnlyCollection<string> hideWords, CoverKinds kinds = CoverKinds.PrivateText)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        var areas = Boxes(screen, hideWords, kinds);
        if (areas.Count == 0 || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty)
        {
            return screen;
        }

        return screen with { ScreenshotPng = Paint(screen.ScreenshotPng, screen.Elements[0].Bounds, areas) };
    }

    /// <summary>
    /// Covers the ticked <paramref name="kinds"/> on the picture. It reads the picture's text with the reader when no text was read yet (in steps that act, VERA reads
    /// none), so private text is covered in every picture. Then the check: the covered picture is read once more, and what is still private on it is covered too.
    /// What is read is used only to cover; the screen's <see cref="ScreenState.Texts"/> stay as they were.
    /// </summary>
    /// <exception cref="PrivacyCheckUnavailableException">Private text or numbers must be covered, but the text can't be read: the picture must not be sent.</exception>
    public static async Task<ScreenState> CoverAsync(ScreenState screen, CoverKinds kinds, CoverTools tools, CancellationToken ct) =>
        (await CoverAndReadAsync(screen, kinds, tools, ct).ConfigureAwait(false)).Covered;

    /// <summary><see cref="CoverAsync"/>, with the text and the pictures it went by, so what is sent as text can follow the picture (<see cref="HideValues"/>).</summary>
    internal static async Task<(ScreenState Covered, IReadOnlyList<ScreenText> Texts, IReadOnlyList<FoundPicture> Pictures)> CoverAndReadAsync(ScreenState screen, CoverKinds kinds, CoverTools tools, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(tools);
        if (kinds == CoverKinds.None || screen.ScreenshotPng.IsEmpty)
        {
            return (screen, screen.Texts, []);
        }

        // No elements: computer vision before the model has found any, or a window that gave none. The picture itself is all there is.
        if (screen.Elements.Count == 0)
        {
            return (screen with { ScreenshotPng = await CoverPictureAsync(screen.ScreenshotPng, kinds, tools, ct).ConfigureAwait(false) }, screen.Texts, []);
        }

        var texts = screen.Texts.Count > 0 || !ReadsText(kinds)
            ? screen.Texts
            : await ReadAsync(screen, kinds, tools.Reader, ct).ConfigureAwait(false) is { } read ? InScreenSpace(read, screen) : [];
        var pictures = await FindPicturesAsync(screen, kinds, tools.Pictures, ct).ConfigureAwait(false);
        List<Box> boxes = [.. Boxes(screen with { Texts = texts }, tools.HideWords, kinds), .. PictureBoxes(pictures, texts, kinds),
            .. kinds.HasFlag(CoverKinds.Photos) ? Photos(screen with { Texts = texts }) : []];
        var covered = boxes.Count == 0 ? screen : screen with { ScreenshotPng = Paint(screen.ScreenshotPng, screen.Elements[0].Bounds, boxes) };
        return (MustRead(kinds) ? await CheckAsync(covered, kinds, tools, boxes, pictures, texts, ct).ConfigureAwait(false) : covered, texts, pictures);
    }

    /// <summary>
    /// <see cref="CoverAsync"/> for a picture nothing is known about yet, such as the one computer vision sends to find the buttons: it goes by the text
    /// read on it alone, and the whole picture counts as the window.
    /// </summary>
    /// <exception cref="PrivacyCheckUnavailableException">As for <see cref="CoverAsync"/>.</exception>
    public static async Task<ReadOnlyMemory<byte>> CoverPictureAsync(ReadOnlyMemory<byte> png, CoverKinds kinds, CoverTools tools, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tools);
        if (kinds == CoverKinds.None || png.IsEmpty)
        {
            return png;
        }

        var (width, height) = Size(png);
        var window = new UiElement(0, "Window", "", new ScreenRect(0, 0, width, height), true, "window");
        return (await CoverAsync(new ScreenState("", [window], png, []), kinds, tools, ct).ConfigureAwait(false)).ScreenshotPng;
    }

    // Kinds that go by the text on the picture. Photos need to know where it is, so as not to take it for one.
    private static bool ReadsText(CoverKinds kinds) => (kinds & (CoverKinds.PrivateText | CoverKinds.Numbers | CoverKinds.Typed | CoverKinds.Photos)) != 0;

    // Kinds that promise something about all the text: without reading it the picture isn't sent. Typed fields are still known from the app's list.
    private static bool MustRead(CoverKinds kinds) => (kinds & (CoverKinds.PrivateText | CoverKinds.Numbers)) != 0;

    /// <summary>What to cover, in screen pixels.</summary>
    public static IReadOnlyList<ScreenRect> Areas(ScreenState screen, IReadOnlyCollection<string> hideWords, CoverKinds kinds = CoverKinds.PrivateText)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(hideWords);
        return [.. Boxes(screen, hideWords, kinds).Select(b => b.Area)];
    }

    /// <param name="Label">What is under it, e.g. <see cref="PersonalData.Email"/>; empty for another part of the same thing.</param>
    private readonly record struct Box(ScreenRect Area, string Label);

    /// <param name="textOnly">Only what is private in the text: the elements are covered already.</param>
    private static List<Box> Boxes(ScreenState screen, IReadOnlyCollection<string> hideWords, CoverKinds kinds, bool textOnly = false)
    {
        // Never the window itself, nor an area as big as a panel: that would black out the picture. The lines inside it are covered one by one.
        var window = screen.Elements.Count > 0 ? screen.Elements[0].Bounds : null;
        var boxes = screen.Elements.Where(e => !textOnly && e.Id >= 1 && !CoveredByWords(e, screen.Texts))
            .Select(e => (e.Bounds, Label: LabelFor(e)))
            .Where(e => e.Label is not null)
            .Select(e => new Box(e.Bounds, e.Label!));

        // Text read, listed or not (in a window about a password it isn't): only its private words when the reader placed them.
        var fields = kinds.HasFlag(CoverKinds.Typed) ? screen.Elements.Where(e => IsField(e) || IsTextArea(e, screen.Elements)).Select(e => e.Bounds).ToList() : [];
        var named = kinds.HasFlag(CoverKinds.PrivateText) ? screen.Elements.Where(e => IsUnreadPrivateField(e, hideWords) && !IsBig(e.Bounds, window)).ToList() : [];
        var lines = screen.Texts.SelectMany(t => PrivateParts(t, hideWords, kinds)
            .Concat(fields.Any(f => Holds(f, t.Bounds)) || named.Any(f => Holds(f.Bounds, t.Bounds) && !IsPlaceholder(t.Text, f)) ? [new Box(t.Bounds, PersonalData.Hidden)] : []));
        var values = kinds.HasFlag(CoverKinds.PrivateText) ? PrivateValues(screen.Elements, screen.Texts, hideWords).Select(v => new Box(v.Value.Bounds, v.Label)) : [];
        return [.. boxes.Concat(lines).Concat(values).DistinctBy(b => b.Area)];

        string? LabelFor(UiElement e)
        {
            var privateText = kinds.HasFlag(CoverKinds.PrivateText);
            if (privateText && IsPassword(e))
            {
                return PersonalData.Password;
            }

            // Before the size check: a photo can fill the window. A small image is an icon, often the only sign of what a button does.
            if (kinds.HasFlag(CoverKinds.Photos) && e.Role == "Image" && IsPhotoSize(e.Bounds))
            {
                return Photo;
            }

            if (IsBig(e.Bounds, window))
            {
                return null;
            }

            if (privateText && (Has(e.Name, hideWords) || Has(e.Value, hideWords)))
            {
                return PersonalData.Parts(e.Name, hideWords).Concat(PersonalData.Parts(e.Value ?? "", hideWords)).First().Label;
            }

            if (privateText && IsField(e) && !string.IsNullOrEmpty(e.Value) && PrivateLabels.Alone(e.Name, hideWords) is { } named)
            {
                return named.Label;
            }

            return (privateText && IsTypedLogin(e))
                || (kinds.HasFlag(CoverKinds.Typed) && IsField(e) && !string.IsNullOrEmpty(e.Value))
                || (kinds.HasFlag(CoverKinds.Numbers) && (HasDigit(e.Value) || (TextLines.Is(e) && HasDigit(e.Name))))
                    ? PersonalData.Hidden
                    : null;
        }

        // The field's own name or a message shown in it, not something typed.
        bool IsPlaceholder(string text, UiElement field) =>
            string.Equals(text.Trim(), field.Name.Trim(), StringComparison.OrdinalIgnoreCase) || PrivateLabels.IsMessage(text) || PrivateLabels.Alone(text, hideWords) is not null;
    }

    /// <summary>What to cover of a line of text, by the ticked kinds; nothing when none of it is private.</summary>
    private static List<Box> PrivateParts(ScreenText line, IReadOnlyCollection<string> hideWords, CoverKinds kinds)
    {
        var parts = kinds.HasFlag(CoverKinds.PrivateText) ? PersonalData.Parts(line.Text, hideWords) : [];
        if (kinds.HasFlag(CoverKinds.Numbers) && HasDigit(line.Text))
        {
            return [new Box(line.Bounds, parts.Count > 0 ? parts[0].Label : PersonalData.Hidden)];
        }

        return parts.Count == 0 ? [] : PrivateWords(line, parts) ?? [new Box(line.Bounds, parts[0].Label)];
    }

    /// <summary>The words of <paramref name="line"/> that hold its private parts; null when one part isn't in any word, so the whole line is covered.</summary>
    private static List<Box>? PrivateWords(ScreenText line, IReadOnlyList<(TextSpan Span, string Label)> parts)
    {
        if (line.Words is not { Count: > 0 } words)
        {
            return null;
        }

        var covered = new List<Box>();
        foreach (var (span, label) in parts)
        {
            var touched = words.Where(w => w.Start < span.Start + span.Length && span.Start < w.Start + w.Length).ToList();
            if (touched.Count == 0)
            {
                return null;
            }

            covered.AddRange(touched.Select((w, i) => new Box(w.Bounds, i == 0 ? label : "")));
        }

        return covered;
    }

    // Further to the right than this many line heights, text may belong to something else: what is right under the label is looked at first.
    private const int NearLines = 12;

    // The rows of a table can be this many line heights apart.
    private const int TableRowLines = 6;

    // Mail often puts a code on a line of its own, a few lines after the one that mentions it. The same number as in the text VERA lists.
    private const int LinesAfterCodeWord = 3;

    /// <summary>
    /// The elements as a model elsewhere may read them: a value the picture has covered because of the label near it isn't in the text either (#31).
    /// What is private by itself is hidden later, with all the text (<see cref="PersonalData"/>).
    /// </summary>
    /// <param name="elements">The window's elements, the text VERA read among them.</param>
    /// <param name="texts">All the text read in the window, in the same space as the elements.</param>
    /// <param name="pictures">The documents found in the window, in the same space: what they say about their owner is hidden too.</param>
    public static IReadOnlyList<UiElement> HideValues(
        IReadOnlyList<UiElement> elements, IReadOnlyList<ScreenText> texts, IReadOnlyCollection<string> hideWords, IReadOnlyList<FoundPicture>? pictures = null)
    {
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(texts);
        ArgumentNullException.ThrowIfNull(hideWords);

        // What the app's list has and the reader didn't read, such as pale text in a field, stands where its element does.
        var unread = elements
            .Where(e => e.Id >= 1 && !IsReadLine(e) && (IsField(e) || e.Role == TextLines.Role) && !texts.Any(t => Holds(e.Bounds, t.Bounds)))
            .Select(e => new ScreenText((IsField(e) ? e.Value : e.Name) ?? "", e.Bounds, 1))
            .Where(t => !string.IsNullOrWhiteSpace(t.Text));
        var hidden = PrivateValues(elements, [.. texts, .. unread], hideWords);

        // Only lines of text: a detail can be as short as "F", which is in the name of many buttons.
        var onCards = (pictures ?? []).Where(p => p.Kind == PictureKind.Document).SelectMany(p => IdCards.PrivateLines(p.Bounds, texts))
            .Concat(CardsByWords(pictures ?? [], texts).SelectMany(card => IdCards.PrivateLines(card, texts))).Select(t => t.Bounds).ToHashSet();
        return hidden.Count == 0 && onCards.Count == 0 ? elements : [.. elements.Select(e => e.Id < 1 ? e : Hide(e))];

        UiElement Hide(UiElement e)
        {
            if (IsReadLine(e))
            {
                if ((hidden.Where(h => h.Value.Bounds == e.Bounds).Select(h => h.Label).FirstOrDefault() ?? (onCards.Contains(e.Bounds) ? PersonalData.Hidden : null)) is { } label)
                {
                    return e with { Name = label, Value = label };
                }

                // Lines read with OCR come from another picture than the text: their boxes can be a pixel off, so they are looked at like any element.
                if (TextLines.Is(e))
                {
                    return e;
                }

                if (onCards.Any(card => Holds(e.Bounds, card) && Holds(card, e.Bounds)))
                {
                    return e with { Name = PersonalData.Hidden, Value = PersonalData.Hidden };
                }
            }

            foreach (var (value, label) in hidden.Where(h => Holds(e.Bounds, h.Value.Bounds)))
            {
                e = IsField(e) && !string.IsNullOrEmpty(e.Value)
                    ? e with { Value = label }
                    : e with { Name = e.Name.Replace(value.Text, label, StringComparison.OrdinalIgnoreCase), Value = e.Value?.Replace(value.Text, label, StringComparison.OrdinalIgnoreCase) };
            }

            return e;
        }
    }

    // The lines that are private for what stands near them, each with the word that goes on its box.
    private static List<(ScreenText Value, string Label)> PrivateValues(IReadOnlyList<UiElement> elements, IReadOnlyList<ScreenText> texts, IReadOnlyCollection<string> hideWords)
    {
        var found = ValuesNearLabels(elements, texts, hideWords);
        var sinceCodeWord = int.MaxValue;
        foreach (var line in texts)
        {
            sinceCodeWord = PrivateLabels.MentionsCode(line.Text) ? 0 : sinceCodeWord == int.MaxValue ? sinceCodeWord : sinceCodeWord + 1;
            if (sinceCodeWord is > 0 and <= LinesAfterCodeWord && PrivateLabels.IsBareCode(line.Text))
            {
                found.Add((line, PersonalData.Code));
            }
        }

        return found;
    }

    // Text recognition often reads "IBAN" and the number as two lines: beside each other in one row, or one right under the other, also as a table's column.
    private static List<(ScreenText Value, string Label)> ValuesNearLabels(IReadOnlyList<UiElement> elements, IReadOnlyList<ScreenText> texts, IReadOnlyCollection<string> hideWords)
    {
        var found = new List<(ScreenText, string)>();
        foreach (var line in texts)
        {
            if (PrivateLabels.Alone(line.Text, hideWords) is not { } label)
            {
                continue;
            }

            var at = line.Bounds;
            var candidates = texts.Where(t => !ReferenceEquals(t, line)).ToList();
            var headers = candidates.Where(t => SameRow(t.Bounds, at)).ToList();

            // Right under it, at most a field's edge away: further down is the next button, not the value. What the app says about the field can be between them.
            // In a table the first row can be further down.
            var under = candidates
                .Where(t => t.Bounds.Y >= at.Y + (at.Height / 2) && !SameRow(t.Bounds, at) && t.Bounds.Y - (at.Y + at.Height) <= (InTable(t) ? TableRowLines : 2) * at.Height
                    && SharesColumn(t.Bounds, at) && !PrivateLabels.IsMessage(t.Text))
                .MinBy(t => t.Bounds.Y);
            var table = under is not null && InTable(under);
            if (IsChoice(elements, line, table))
            {
                continue;
            }

            var beside = headers.Where(t => t.Bounds.X >= at.X + (at.Width / 2)).MinBy(t => t.Bounds.X);
            var near = beside is not null && beside.Bounds.X - (at.X + at.Width) <= NearLines * at.Height;

            // Private by itself, so covered already (or VERA's own "[email]" on its box): then nothing under the label is its value.
            if (near && (Has(beside!.Text, hideWords) || (IsValue(beside, sameRow: true) && PrivateLabels.IsSureValue(beside.Text, label.Shape))))
            {
                Cover(beside);
                CoverBelow(beside, inTable: false);

                // Words without a number may be a table's next header: then the values are under the label.
                if (!table || Has(beside.Text, hideWords) || HasDigit(beside.Text))
                {
                    continue;
                }
            }

            var hasUnder = under is not null && (Has(under.Text, hideWords) || IsValue(under, sameRow: false));
            if (hasUnder || (table && IsEmptyCell(under!)))
            {
                Cover(under!);
                CoverBelow(under!, table);
            }

            // One word beside the label may be a link ("Reveal") or the value: both are covered. Far to the right only when nothing is under the label.
            if (beside is not null && (near || !hasUnder) && IsValue(beside, sameRow: true))
            {
                Cover(beside);
            }

            // What is private by itself is covered by its own words, but the rest of an address with a phone number in it is private too.
            void Cover(ScreenText value)
            {
                if (!IsEmptyCell(value) && (!Has(value.Text, hideWords) || (label.Shape is PrivateLabels.Shape.Text && !IsOwnLabel(value.Text, hideWords))))
                {
                    found.Add((value, label.Label));
                }
            }

            // The next lines of an address, and the other rows of a table's column: close under each other, with the same left edge (in a table also the right one).
            void CoverBelow(ScreenText value, bool inTable)
            {
                for (var last = value; ;)
                {
                    var next = candidates
                        .Where(t => t.Bounds.Y > last.Bounds.Y + (last.Bounds.Height / 2) && !SameRow(t.Bounds, last.Bounds)
                            && t.Bounds.Y - (last.Bounds.Y + last.Bounds.Height) <= (inTable && InTable(t) ? TableRowLines : 1) * last.Bounds.Height
                            && (Math.Abs(t.Bounds.X - last.Bounds.X) <= last.Bounds.Height || (inTable && SharesColumn(t.Bounds, at))))
                        .MinBy(t => t.Bounds.Y);

                    // Another text under the label in the same row is the next label, and this is its value.
                    if (next is null || candidates.Any(t => !ReferenceEquals(t, next) && SameRow(t.Bounds, next.Bounds) && t.Bounds.X < next.Bounds.X && SharesColumn(t.Bounds, at)))
                    {
                        return;
                    }

                    if (!Has(next.Text, hideWords) && !(inTable && IsEmptyCell(next)))
                    {
                        var more = label.Shape switch
                        {
                            PrivateLabels.Shape.Number => PrivateLabels.StartsWithNumber(next.Text),
                            PrivateLabels.Shape.Word or PrivateLabels.Shape.Password => PrivateLabels.IsSureValue(next.Text, label.Shape),
                            _ => true,
                        };
                        if (!more || !IsValue(next, sameRow: false))
                        {
                            return;
                        }
                    }

                    Cover(next);
                    last = next;
                }
            }

            // In a row with another text that stands under another text of the label's row.
            bool InTable(ScreenText t) =>
                candidates.Any(o => !ReferenceEquals(o, t) && SameRow(o.Bounds, t.Bounds) && headers.Any(h => SharesColumn(o.Bounds, h.Bounds)));

            bool IsValue(ScreenText t, bool sameRow) =>
                PrivateLabels.CanBeValue(t.Text, label.Shape, sameRow) && PrivateLabels.Alone(t.Text, hideWords) is null && PersonalData.Parts(t.Text, hideWords).Count == 0
                && !elements.Any(e => e.Id >= 1 && IsControl(e) && !(table && e.Role == "ListItem") && Holds(e.Bounds, t.Bounds) && !Holds(e.Bounds, at));
        }

        return found;

        // A dash, or a message, where a table has no value.
        static bool IsEmptyCell(ScreenText t) => !t.Text.Any(char.IsLetterOrDigit) || PrivateLabels.IsMessage(t.Text);
    }

    private static bool SharesColumn(ScreenRect a, ScreenRect b) => a.X < b.X + b.Width && b.X < a.X + a.Width;

    private static bool IsControl(UiElement e) => e.Role is "Button" or "SplitButton" or "Hyperlink" || IsChoice(e);

    private static bool IsChoice(UiElement e) => e.Role is "MenuItem" or "TabItem" or "RadioButton" or "CheckBox" or "ListItem" or "TreeItem";

    // "Password" as a menu's or a list's item is something to pick, not the label of a value. A table's cells are list items too.
    private static bool IsChoice(IReadOnlyList<UiElement> elements, ScreenText line, bool inTable) =>
        elements.Any(e => e.Id >= 1 && IsChoice(e) && !(inTable && e.Role == "ListItem") && Holds(e.Bounds, line.Bounds) && string.Equals(e.Name.Trim(), line.Text.Trim(), StringComparison.OrdinalIgnoreCase));

    private static bool SameRow(ScreenRect a, ScreenRect b) => Math.Abs((a.Y + (a.Height / 2)) - (b.Y + (b.Height / 2))) * 2 < Math.Min(a.Height, b.Height);

    // A line of text read off the picture: one VERA adds to the list (TextLines), or, read with OCR in Pure Computer Vision, one of the window's elements (ReadText).
    private static bool IsReadLine(UiElement e) => TextLines.Is(e) || (e.Source == ElementSource.Vision && e.Role == VisionRoles.ReadText);

    private static bool HasDigit(string? text) => text is not null && text.Any(char.IsDigit);

    // The middle of the line lies in the field: recognised boxes are a little off, and text can reach past a field's edge.
    private static bool Holds(ScreenRect field, ScreenRect line)
    {
        var (x, y) = (line.X + (line.Width / 2), line.Y + (line.Height / 2));
        return x >= field.X && x < field.X + field.Width && y >= field.Y && y < field.Y + field.Height;
    }

    // A line text reading listed as an element, whose own line with the same text and place has word places: the line covers only its words.
    // Not when text reading put a placeholder in it (a login value, a code on its own line): that copy is covered whole.
    private static bool CoveredByWords(UiElement e, IReadOnlyList<ScreenText> texts) =>
        TextLines.Is(e) && texts.Any(t => t.Words is { Count: > 0 } && t.Bounds == e.Bounds && string.Equals(t.Text, e.Name, StringComparison.Ordinal));

    // A password field, whatever is in it.
    private static bool IsPassword(UiElement e) => IsField(e) && PasswordWords.Mentions(e.Name);

    // A login field once something is typed in it. Not a big text area named like one ("Email message"): that is checked for its size first.
    private static bool IsTypedLogin(UiElement e) => IsField(e) && LoginField().IsMatch(e.Name) && !string.IsNullOrEmpty(e.Value);

    // A field for something private whose value isn't known, as computer vision finds them: the text in it is all there is to go by.
    private static bool IsUnreadPrivateField(UiElement e, IReadOnlyCollection<string> hideWords) =>
        e.Value is null && IsField(e) && (LoginField().IsMatch(e.Name) || PrivateLabels.Alone(e.Name, hideWords) is not null);

    // Personal data by the text rules, or a placeholder text reading put where a login value or a code was.
    private static bool Has(string? text, IReadOnlyCollection<string> hideWords) => !string.IsNullOrEmpty(text) && PersonalData.Parts(text, hideWords).Count > 0;

    // More than a quarter of the window.
    private static bool IsBig(ScreenRect area, ScreenRect? window) =>
        window is not null && (long)area.Width * area.Height * 4 > (long)window.Width * window.Height;

    // Not "Document": a web page is one, and covering it would black out the page.
    private static bool IsField(UiElement e) => e.Role is "Edit" or "ComboBox";

    // A "Document" that is written in, as Notepad's page. A web page is one too: it has its address as value, or controls in it.
    private static bool IsTextArea(UiElement e, IReadOnlyList<UiElement> elements) =>
        e.Role == "Document" && (e.Source == ElementSource.Vision || !string.IsNullOrEmpty(e.Value)) && !PageAddress().IsMatch(e.Value ?? "")
        && !elements.Any(c => !ReferenceEquals(c, e) && c.Id >= 1 && (IsControl(c) || IsField(c)) && Holds(e.Bounds, c.Bounds));

    // The covered copy, read once more: a line still private gets its private words covered, or all of it when they can't be placed.
    private static async Task<ScreenState> CheckAsync(
        ScreenState covered, CoverKinds kinds, CoverTools tools, List<Box> painted, IReadOnlyList<FoundPicture> pictures, IReadOnlyList<ScreenText> texts, CancellationToken ct)
    {
        if (await ReadAsync(covered, kinds, tools.Reader, ct).ConfigureAwait(false) is not { } read)
        {
            return covered;
        }

        // By the same rules, so a value beside its label counts here too. VERA's own words on the boxes aren't private.
        var lines = InScreenSpace(read, covered);
        var own = lines.Where(line => IsOwnLabel(line.Text, tools.HideWords)).ToList();

        // A card's label that was read well the first time can be read in pieces beside a box: it still isn't private.
        var labels = Cards(pictures, texts, kinds).SelectMany(card => texts.Where(t => Holds(card, t.Bounds)).Except(IdCards.PrivateLines(card, texts))).Select(t => t.Bounds).ToList();
        var areas = Boxes(covered with { Texts = lines }, tools.HideWords, kinds & (CoverKinds.PrivateText | CoverKinds.Numbers), textOnly: true)
            .Where(box => !own.Any(line => Holds(line.Bounds, box.Area)))
            .Concat(Cards(pictures, texts, kinds).SelectMany(card => lines.Where(l => Holds(card, l.Bounds) && !painted.Any(p => Holds(p.Area, l.Bounds))))
                .SelectMany(l => IdCards.Details(l, labels)).Select(area => new Box(area, PersonalData.Hidden)))
            .ToList();
        return areas.Count == 0 ? covered : covered with { ScreenshotPng = Paint(covered.ScreenshotPng, covered.Elements[0].Bounds, areas) };
    }

    private static bool IsOwnLabel(string text, IReadOnlyCollection<string> hideWords) =>
        PersonalData.Parts(text, hideWords) is { Count: > 0 } parts && parts.All(p => string.Equals(text.Substring(p.Span.Start, p.Span.Length), p.Label, StringComparison.Ordinal));

    // Null when the text can't be read and no ticked kind depends on all of it: covering what is known is better than sending nothing.
    private static async Task<IReadOnlyList<ScreenText>?> ReadAsync(ScreenState screen, CoverKinds kinds, ITextReader? reader, CancellationToken ct)
    {
        if (reader is null)
        {
            return MustRead(kinds) ? throw new PrivacyCheckUnavailableException("this system has no text recognition.") : null;
        }

        try
        {
            return await reader.ReadAsync(screen.ScreenshotPng, ct).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Whatever went wrong, the text is unknown: the picture is stopped, or the fields are still covered.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return MustRead(kinds) ? throw new PrivacyCheckUnavailableException(e.Message, e) : null;
        }
    }

    // Faces, documents and codes, by the ticked kinds. Unlike for text, a failure doesn't stop the picture: they can be looked for, not promised.
    public static async Task<IReadOnlyList<FoundPicture>> FindPicturesAsync(ScreenState screen, CoverKinds kinds, IPictureFinder? finder, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (finder is null || screen.Elements.Count == 0 || screen.ScreenshotPng.IsEmpty || (kinds & (CoverKinds.Faces | CoverKinds.Documents | CoverKinds.Codes)) == 0)
        {
            return [];
        }

        try
        {
            var found = await finder.FindAsync(screen.ScreenshotPng, ct).ConfigureAwait(false);
            var move = ToScreenSpace(screen);
            return [.. found.Select(f => f with { Bounds = move(f.Bounds) })];
        }
#pragma warning disable CA1031 // Whatever went wrong in the system's detectors, the text is still covered.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return [];
        }
    }

    private static IEnumerable<ScreenRect> Cards(IReadOnlyList<FoundPicture> pictures, IReadOnlyList<ScreenText> texts, CoverKinds kinds) =>
        kinds.HasFlag(CoverKinds.Documents) ? CardsFound(pictures).Concat(CardsByWords(pictures, texts)) : [];

    private static IEnumerable<ScreenRect> CardsFound(IReadOnlyList<FoundPicture> pictures) => pictures.Where(p => p.Kind == PictureKind.Document).Select(p => p.Bounds);

    private static IReadOnlyList<ScreenRect> CardsByWords(IReadOnlyList<FoundPicture> pictures, IReadOnlyList<ScreenText> texts) =>
        IdCards.KnownByWords(texts, [.. pictures.Where(p => p.Kind == PictureKind.Face).Select(p => p.Bounds)], [.. CardsFound(pictures)]);

    private static List<Box> PictureBoxes(IReadOnlyList<FoundPicture> pictures, IReadOnlyList<ScreenText> texts, CoverKinds kinds)
    {
        var faces = pictures.Where(p => p.Kind == PictureKind.Face).Select(p => p.Bounds).ToList();
        return
        [
            .. kinds.HasFlag(CoverKinds.Faces) ? faces.Select(f => new Box(f, IdCards.Face)) : [],
            .. kinds.HasFlag(CoverKinds.Documents)
                ? CardsFound(pictures).SelectMany(card => IdCards.Parts(card, faces, texts))
                    .Concat(CardsByWords(pictures, texts).SelectMany(card => IdCards.Parts(card, faces, texts, byWords: true))).Select(p => new Box(p.Area, p.Label))
                : [],
            .. kinds.HasFlag(CoverKinds.Codes) ? pictures.Where(p => p.Kind == PictureKind.Code).Select(p => new Box(p.Bounds, "[barcode]")) : [],
        ];
    }

    private const string Photo = "[photo]";

    private static bool IsPhotoSize(ScreenRect area) => area.Width >= PhotoAreas.MinSize && area.Height >= PhotoAreas.MinSize;

    // Photos the app's list doesn't have. Their size counts on the screen too: on a Retina Mac an icon has twice the pixels.
    private static IEnumerable<Box> Photos(ScreenState screen)
    {
        var lines = screen.Texts.Select(t => t.Bounds).Select(ToPicture(screen)).ToList();
        return PhotoAreas.Find(screen.ScreenshotPng, lines).Select(ToScreenSpace(screen)).Where(IsPhotoSize).Select(area => new Box(area, Photo));
    }

    private static (int Width, int Height) Size(ReadOnlyMemory<byte> png)
    {
        using var codec = SKCodec.Create(new MemoryStream(png.ToArray())) ?? throw new ArgumentException("The screenshot is not an image.", nameof(png));
        return (codec.Info.Width, codec.Info.Height);
    }

    private static List<ScreenText> InScreenSpace(IReadOnlyList<ScreenText> read, ScreenState screen)
    {
        var move = ToScreenSpace(screen);
        return [.. read.Select(t => t.Moved(move))];
    }

    // From the picture's pixels to the screen's, as the element bounds are.
    private static Func<ScreenRect, ScreenRect> ToScreenSpace(ScreenState screen)
    {
        var (window, scale) = (screen.Elements[0].Bounds, ScreenPixelsPerPicturePixel(screen));
        return b => new ScreenRect(
            window.X + (int)Math.Round(b.X * scale), window.Y + (int)Math.Round(b.Y * scale), (int)Math.Ceiling(b.Width * scale), (int)Math.Ceiling(b.Height * scale));
    }

    private static Func<ScreenRect, ScreenRect> ToPicture(ScreenState screen)
    {
        var (window, scale) = (screen.Elements[0].Bounds, ScreenPixelsPerPicturePixel(screen));
        return b => new ScreenRect(
            (int)Math.Round((b.X - window.X) / scale), (int)Math.Round((b.Y - window.Y) / scale), (int)Math.Ceiling(b.Width / scale), (int)Math.Ceiling(b.Height / scale));
    }

    private static double ScreenPixelsPerPicturePixel(ScreenState screen)
    {
        var window = screen.Elements[0].Bounds;
        using var codec = SKCodec.Create(new MemoryStream(screen.ScreenshotPng.ToArray()));
        return codec is not null && codec.Info.Width > 0 && window.Width > 0 ? (double)window.Width / codec.Info.Width : 1;
    }

    /// <summary>
    /// The boxes as they are drawn: one for words beside each other, none inside another. A bigger box takes the more exact word of one that fills most of it.
    /// Together they cover at least what they covered before.
    /// </summary>
    internal static IReadOnlyList<(ScreenRect Area, string Label)> Tidy(IEnumerable<(ScreenRect Area, string Label)> boxes)
    {
        var tidy = new List<(ScreenRect Area, string Label)>();
        foreach (var next in boxes)
        {
            var box = next;

            // A joined box can reach the next one, so look again until it reaches none.
            while (tidy.FindIndex(t => Joins(t.Area, box.Area)) is >= 0 and var i)
            {
                box = (Union(tidy[i].Area, box.Area), Better(tidy[i], box));
                tidy.RemoveAt(i);
            }

            tidy.Add(box);
        }

        return tidy;

        static bool Joins(ScreenRect a, ScreenRect b) =>
            Inside(a, b) || Inside(b, a) || LieOnEachOther(a, b)
            || (SameRow(a, b) && Math.Max(a.Height, b.Height) <= 2 * Math.Min(a.Height, b.Height)
                && Math.Max(a.X, b.X) - Math.Min(a.X + a.Width, b.X + b.Width) <= Math.Min(a.Height, b.Height) * 2 / 3);

        // One box around both hides at most a quarter more than the two do.
        static bool LieOnEachOther(ScreenRect a, ScreenRect b)
        {
            var width = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
            var height = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
            return width > 0 && height > 0 && Size(Union(a, b)) * 4 <= (Size(a) + Size(b) - ((long)width * height)) * 5;
        }

        static bool Inside(ScreenRect a, ScreenRect b) => a.X >= b.X && a.Y >= b.Y && a.X + a.Width <= b.X + b.Width && a.Y + a.Height <= b.Y + b.Height;

        static ScreenRect Union(ScreenRect a, ScreenRect b)
        {
            var (x, y) = (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
            return new ScreenRect(x, y, Math.Max(a.X + a.Width, b.X + b.Width) - x, Math.Max(a.Y + a.Height, b.Y + b.Height) - y);
        }

        static string Better((ScreenRect Area, string Label) a, (ScreenRect Area, string Label) b)
        {
            var (big, small) = Size(a.Area) >= Size(b.Area) ? (a, b) : (b, a);
            return big.Label.Length == 0 || (big.Label == PersonalData.Hidden && small.Label.Length > 0 && Size(small.Area) * 2 >= Size(big.Area)) ? small.Label : big.Label;
        }

        static long Size(ScreenRect r) => (long)r.Width * r.Height;
    }

    // The picture may have more pixels than the window has screen pixels (two per point on a Retina Mac).
    private static byte[] Paint(ReadOnlyMemory<byte> png, ScreenRect window, List<Box> boxes)
    {
        using var bitmap = SKBitmap.Decode(png.ToArray()) ?? throw new ArgumentException("The screenshot is not an image.", nameof(png));
        var scaleX = window.Width > 0 ? (float)bitmap.Width / window.Width : 1f;
        var scaleY = window.Height > 0 ? (float)bitmap.Height / window.Height : 1f;
        var tidy = Tidy(boxes.Select(b => (b.Area, b.Label)));

        // A big picture, such as computer vision's on a Retina Mac, has big text: the words on the boxes grow with it.
        var biggest = Math.Max(MaxLabelSize * scaleY, bitmap.Width / 64f);
        using (var canvas = new SKCanvas(bitmap))
        using (var black = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Fill, IsAntialias = true })
        using (var edge = new SKPaint { Color = Edge, Style = SKPaintStyle.Stroke, StrokeWidth = scaleY, IsAntialias = true })
        using (var white = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            foreach (var (area, _) in tidy)
            {
                // The corners are cut only from the margin, never from what is covered. The line around it shows where the box ends on a dark page.
                var box = OnPicture(area);
                canvas.DrawRoundRect(box, Corner * scaleX, Corner * scaleY, black);
                box.Inflate(-scaleX / 2, -scaleY / 2);
                canvas.DrawRoundRect(box, Corner * scaleX, Corner * scaleY, edge);
            }

            // After all the boxes, so none paints over another's label. Kept inside its box, so it never hides the app's own text.
            foreach (var (area, label) in tidy.Where(b => b.Label.Length > 0 && b.Area.Height >= MinLabelHeight))
            {
                var box = OnPicture(area);
                using var font = new SKFont { Size = Math.Min(box.Height * 0.6f, biggest) };
                var room = box.Width - (2 * Margin * scaleX);
                if (font.MeasureText(label) is var width && width > room)
                {
                    font.Size *= room / width;
                }

                // Smaller than this nobody can read it, the model neither.
                if (font.Size >= MinLabelSize * scaleY)
                {
                    canvas.DrawText(label, box.MidX, box.MidY + (font.Size * 0.34f), SKTextAlign.Center, font, white);
                }
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();

        SKRect OnPicture(ScreenRect area) => SKRect.Create(
            (area.X - window.X - Margin) * scaleX, (area.Y - window.Y - Margin) * scaleY, (area.Width + (2 * Margin)) * scaleX, (area.Height + (2 * Margin)) * scaleY);
    }

    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*://|about:)\S*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PageAddress();

    [GeneratedRegex(@"\b(user\s*name|username|user|login|log\s*in|e-?mail|account|account\s*name|utilizator)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LoginField();
}
