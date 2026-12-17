using Microsoft.Extensions.AI;

using NSubstitute;

using SkiaSharp;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>
/// An ID card on the screen (#31): the photo and the person's details are covered, what is printed on every card stays, and a card VERA can't make out is covered whole.
/// All data is made up.
/// </summary>
public sealed class IdCardTests
{
    private static readonly UiElement Window = new(0, "Window", "Letter", new ScreenRect(0, 0, 1000, 700), true, "window");
    private static readonly ScreenRect Card = new(100, 100, 640, 400);
    private static readonly ScreenRect Face = new(160, 260, 100, 120);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly ScreenText[] Printed =
    [
        Line("ROMÂNIA CARTE DE IDENTITATE", 300, 120), Line("Nume /Surname", 360, 170), Line("Prenume /Given names", 360, 220), Line("Sex / Sex", 360, 290),
        Line("Cetăţenie /Nationality", 440, 290), Line("Data naşterii /Date of birth", 560, 290), Line("CNP /PIN", 360, 330), Line("Semnătura titularului / Holder's signature", 360, 410),
    ];

    private static readonly ScreenText[] Private =
    [
        Line("POPESCU", 360, 184), Line("MARIA", 360, 234), Line("ELENA", 360, 254), Line("F", 360, 304), Line("ROU", 440, 304), Line("03 07 1990", 560, 304), Line("2900703123456", 360, 344),
    ];

    [Fact]
    public async Task Only_the_private_parts_of_a_card_are_covered()
    {
        using var picture = await CoveredAsync([.. Printed, .. Private], Card, Face);

        Private.Where(t => !IsCovered(picture, t.Bounds)).Select(t => t.Text).ShouldBeEmpty();
        Printed.Where(t => IsTouched(picture, t.Bounds)).Select(t => t.Text).ShouldBeEmpty();
        IsCovered(picture, Face).ShouldBeTrue();
        picture.GetPixel(720, 480).ShouldBe(SKColors.Magenta);
    }

    // The hair, the clothes and the background of the photo say who it is too.
    [Fact]
    public async Task The_whole_photo_is_covered_not_only_the_face()
    {
        using var picture = await CoveredAsync([.. Printed, .. Private], Card, Face);

        IsCovered(picture, new ScreenRect(130, 200, 160, 240)).ShouldBeTrue();
    }

    // Handwriting isn't read as text.
    [Fact]
    public async Task The_place_of_the_signature_is_covered()
    {
        using var picture = await CoveredAsync([.. Printed, .. Private], Card, Face);

        IsCovered(picture, new ScreenRect(365, 430, 150, 30)).ShouldBeTrue();
    }

    // Text recognition misses a single letter or pale print: the place under a label is covered whether or not something was read there.
    [Fact]
    public async Task A_value_that_wasnt_read_is_covered_by_its_place()
    {
        using var picture = await CoveredAsync([.. Printed], Card, Face);

        Private.Where(t => t.Text != "ELENA" && !IsCovered(picture, Start(t.Bounds))).Select(t => t.Text).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_card_that_cant_be_made_out_is_covered_whole()
    {
        using var unread = await CoveredAsync([], Card, Face);
        using var fewLabels = await CoveredAsync([Printed[0], Printed[1], Private[0]], Card, Face);
        using var noFace = await CoveredAsync([.. Printed, .. Private], Card);

        new[] { unread, fewLabels, noFace }.ShouldAllBe(p => IsCovered(p, Card));
    }

    // Without the label there is no telling where the signature is. An old Romanian card has none, but a series.
    [Fact]
    public async Task A_card_whose_signature_cant_be_placed_is_covered_whole()
    {
        ScreenText[] rest = [.. Printed.Where(t => !t.Text.StartsWith("Semn", StringComparison.Ordinal)), .. Private];

        using var newCard = await CoveredAsync(rest, Card, Face);
        using var oldCard = await CoveredAsync([.. rest, Line("SERIA XV NR 123456", 360, 145)], Card, Face);

        IsCovered(newCard, Card).ShouldBeTrue();
        IsCovered(oldCard, Card).ShouldBeFalse();
    }

    // "Cetäfenie" is how text recognition reads "Cetăţenie". A surname close to a printed word is still a surname.
    [Fact]
    public async Task A_misread_label_stays_and_a_name_like_a_printed_word_is_covered()
    {
        var misread = Line("Cetäfenie /Nationality", 440, 290);
        var name = Line("ROMANI", 360, 184);

        using var picture = await CoveredAsync([.. Printed.Where(t => t.Bounds != misread.Bounds), misread, name, .. Private.Skip(1)], Card, Face);

        IsTouched(picture, misread.Bounds).ShouldBeFalse();
        IsCovered(picture, name.Bounds).ShouldBeTrue();
    }

    // Seen on 15 Dec: "CARTE DE [hidden]". The title says what kind of card it is, not whose.
    [Theory]
    [InlineData("ROMÂNIA CARTE DE IDENTITATÈ")]
    [InlineData("ROMÂNIA CARTE DE IDENTITATE2")]
    [InlineData("CARTE DE IDENTITAT")]
    [InlineData("CARTE DE IDENTITATIE")]
    [InlineData("IDENTITATE")]
    [InlineData("IDENTITV CARD")]
    [InlineData("*RO")]
    [InlineData("FRO")]
    [InlineData("5)")]
    [InlineData("CNP / P/N")]
    [InlineData("CNP /P1N")]
    [InlineData("Nume /Sumame")]
    [InlineData("Semnätura titularului / Holder's signat")]
    [InlineData("Semnätura titularului / Holder's signatt")]
    [InlineData("Semnätura titularului / Holder's signati")]
    public void What_is_printed_on_every_card_stays_when_it_is_misread(string text) => IdCards.Details(Line(text, 300, 120)).ShouldBeEmpty();

    [Theory]
    [InlineData("IDENTITATE POPESCU")]
    [InlineData("ROMANA")]
    [InlineData("NUMA")]
    [InlineData("Sex / Sex F")]
    [InlineData("CNP 2900703123456")]
    [InlineData("SP123456")]
    [InlineData("D Manole")]
    public void A_detail_is_never_taken_for_a_misread_word(string text) => IdCards.Details(Line(text, 300, 120)).ShouldNotBeEmpty();

    // "[hidden]" on top of "[hidden]" can't be read.
    [Fact]
    public void The_boxes_on_a_card_dont_overlap()
    {
        var parts = IdCards.Parts(Card, [Face], [.. Printed, .. Private]);

        var overlaps = parts.SelectMany((a, i) => parts.Skip(i + 1).Where(b => Overlap(Grown(a.Area), Grown(b.Area))).Select(b => (a, b)));
        overlaps.ShouldBeEmpty();

        static ScreenRect Grown(ScreenRect r) => new(r.X - 3, r.Y - 3, r.Width + 6, r.Height + 6);
        static bool Overlap(ScreenRect a, ScreenRect b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
    }

    // Zoomed in, the card is most of the window and the finder gives only the face; Windows' finder never gives cards. The words on it still say it is one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_card_the_finder_didnt_give_is_known_by_its_words(bool face)
    {
        using var picture = await CoveredAsync([.. Printed, .. Private], null, face ? [Face] : [], then: Printed);

        Private.Where(t => !IsCovered(picture, t.Bounds)).Select(t => t.Text).ShouldBeEmpty();
        Printed.Where(t => IsTouched(picture, t.Bounds)).Select(t => t.Text).ShouldBeEmpty();
        IsCovered(picture, new ScreenRect(130, 200, 160, 240)).ShouldBe(face);
    }

    [Fact]
    public void The_details_on_a_card_known_by_its_words_are_hidden_in_the_text_too()
    {
        ScreenText[] lines = [.. Printed, .. Private, Line("Dear Maria", 360, 620)];
        UiElement[] elements = [Window, .. lines.Select((t, i) => new UiElement(i + 1, "Text", t.Text, t.Bounds, true, $"Text:{t.Text}", t.Text, ElementSource.Vision))];

        ScreenPrivacy.HideValues(elements, lines, []).Select(e => e.Name)
            .ShouldBe(["Letter", .. Printed.Select(t => t.Text), .. Enumerable.Repeat("[hidden]", Private.Length), "Dear Maria"]);
    }

    // A form asks for the same things, but no form has an ID card's title, its labels and a place to sign all at once.
    [Fact]
    public async Task A_form_with_a_name_and_a_birth_date_is_not_a_card()
    {
        ScreenText[] form = [Line("New customer", 360, 120), Line("Surname", 360, 170), Line("Given names", 360, 220), Line("Nationality", 360, 290), Line("Delivery notes", 360, 330)];

        using var picture = await CoveredAsync(form, null, [], then: form);

        form.Where(t => IsTouched(picture, t.Bounds)).Select(t => t.Text).ShouldBeEmpty();
    }

    [Fact]
    public async Task Text_outside_the_card_is_left_alone()
    {
        var outside = Line("Dear Maria, see the card", 360, 560);

        using var picture = await CoveredAsync([.. Printed, .. Private, outside], Card, Face);

        IsTouched(picture, outside.Bounds).ShouldBeFalse();
    }

    // The second reading of the covered picture finds what the first one missed, also a name, which no rule knows by itself.
    [Fact]
    public async Task A_name_only_the_check_reads_is_covered_too()
    {
        var late = Line("IOANA", 560, 234);

        using var picture = await CoveredAsync([.. Printed, .. Private], Card, [Face], then: [.. Printed, late]);

        IsCovered(picture, late.Bounds).ShouldBeTrue();
    }

    // With boxes drawn beside them, labels are read in pieces: "Cetă", "enie". They were read whole the first time.
    [Fact]
    public async Task A_label_read_worse_by_the_check_stays_but_a_number_there_doesnt()
    {
        ScreenText[] pieces = [Line("Cetx", 440, 290), Line("ate", 620, 290), Line("Hold3r 990101", 450, 410)];

        using var picture = await CoveredAsync([.. Printed, .. Private], Card, [Face], then: pieces);

        IsTouched(picture, pieces[0].Bounds).ShouldBeFalse();
        IsTouched(picture, pieces[1].Bounds).ShouldBeFalse();
        IsTouched(picture, new ScreenRect(450, 410, 30, 10)).ShouldBeFalse();
        IsCovered(picture, new ScreenRect(485, 410, 30, 10)).ShouldBeTrue();
    }

    // A single letter isn't read at some sizes, and is close under its label: the top of an "F" says what it is.
    [Fact]
    public async Task An_unread_value_close_under_its_label_is_covered_to_its_top()
    {
        using var picture = await CoveredAsync([.. Printed], Card, Face);

        IsCovered(picture, new ScreenRect(360, 300, 9, 14)).ShouldBeTrue();
    }

    [Fact]
    public void The_details_on_a_card_are_hidden_in_the_text_too()
    {
        ScreenText[] lines = [.. Printed, .. Private, Line("Dear Maria", 360, 560)];
        UiElement[] elements = [Window, new UiElement(1, "Button", "File", new ScreenRect(350, 280, 60, 40), true, "b"), .. lines.Select((t, i) => new UiElement(i + 2, "Text", t.Text, t.Bounds, true, $"Text:{t.Text}", t.Text, ElementSource.Vision))];
        FoundPicture[] found = [new(PictureKind.Face, Face), new(PictureKind.Document, Card)];

        var told = ScreenPrivacy.HideValues(elements, lines, [], found).Select(e => e.Name).ToList();

        told.ShouldBe(["Letter", "File", .. Printed.Select(t => t.Text), .. Enumerable.Repeat("[hidden]", Private.Length), "Dear Maria"]);
    }

    // Pure Computer Vision reads the window with OCR: its lines are the elements, with the role ReadText, and are hidden like the text lines VERA adds.
    [Fact]
    public void The_details_on_a_card_read_with_ocr_are_hidden_in_the_text_too()
    {
        ScreenText[] lines = [.. Printed, .. Private];
        UiElement[] elements = [Window, .. lines.Select((t, i) => new UiElement(i + 1, "ReadText", t.Text, t.Bounds, true, $"vision:ReadText:{t.Text}", t.Text, ElementSource.Vision))];
        FoundPicture[] found = [new(PictureKind.Face, Face), new(PictureKind.Document, Card)];

        var told = ScreenPrivacy.HideValues(elements, lines, [], found);

        told.Select(e => e.Name).ShouldBe(["Letter", .. Printed.Select(t => t.Text), .. Enumerable.Repeat("[hidden]", Private.Length)]);
        told.Skip(1 + Printed.Length).Select(e => e.Value).ShouldAllBe(v => v == "[hidden]");
    }

    // The elements are read off another picture than the text, so their boxes can be a pixel off.
    [Fact]
    public void The_details_on_a_card_read_with_ocr_a_pixel_off_are_hidden_too()
    {
        ScreenText[] lines = [.. Printed, .. Private];
        UiElement[] elements =
        [
            Window,
            .. lines.Select((t, i) => new UiElement(
                i + 1, "ReadText", t.Text, t.Bounds with { X = t.Bounds.X + 1, Y = t.Bounds.Y - 1, Width = t.Bounds.Width + 2 }, true, $"vision:ReadText:{t.Text}", t.Text, ElementSource.Vision)),
        ];
        FoundPicture[] found = [new(PictureKind.Face, Face), new(PictureKind.Document, Card)];

        var told = ScreenPrivacy.HideValues(elements, lines, [], found);

        told.Select(e => e.Name).ShouldBe(["Letter", .. Printed.Select(t => t.Text), .. Enumerable.Repeat("[hidden]", Private.Length)]);
    }

    [Fact]
    public void All_text_on_a_card_that_cant_be_made_out_is_hidden()
    {
        ScreenText[] lines = [Printed[0], Private[0]];
        UiElement[] elements = [Window, .. lines.Select((t, i) => new UiElement(i + 1, "Text", t.Text, t.Bounds, true, $"Text:{t.Text}", t.Text, ElementSource.Vision))];

        ScreenPrivacy.HideValues(elements, lines, [], [new(PictureKind.Face, Face), new(PictureKind.Document, Card)]).Select(e => e.Name).ShouldBe(["Letter", "[hidden]", "[hidden]"]);
    }

    // Find and steps: the name under the black box must not be in the list beside the picture.
    [Fact]
    public async Task The_model_gets_no_detail_of_the_card_as_text()
    {
        var client = new RecordingChatClient("""{"action":"fail","target":null,"reason":"r"}""");
        ScreenText[] lines = [.. Printed, .. Private];
        UiElement[] elements = [Window, .. lines.Select((t, i) => new UiElement(i + 1, "Text", t.Text, t.Bounds, true, $"Text:{t.Text}", t.Text, ElementSource.Vision))];
        var screen = new ScreenState("Letter", elements, SetOfMarksTests.WhitePng(1000, 700), []) { Texts = lines };

        await new ChatLlmClient(new PersonalDataChatClient(client, []), hideWords: [], textReader: Reads(Printed), pictures: Finds(Card, Face))
            .DecideNextActionAsync(new TestTask("t", "t", new AppTarget("Letter", AppPlatform.Desktop, "")), screen, [], Ct);

        var sent = client.Calls[0].Messages[1].Text;
        Private.Select(t => t.Text).Where(v => v.Length > 3 && sent.Contains(v, StringComparison.Ordinal)).ShouldBeEmpty();
        sent.ShouldContain("Surname");
    }

    private static Task<SKBitmap> CoveredAsync(ScreenText[] read, ScreenRect card, params ScreenRect[] faces) => CoveredAsync(read, card, faces, then: read);

    private static async Task<SKBitmap> CoveredAsync(ScreenText[] read, ScreenRect? card, ScreenRect[] faces, ScreenText[] then)
    {
        var screen = new ScreenState("Letter", [Window], MagentaPng(), []) { Texts = read };

        // A line still under its box isn't read again.
        var again = then.Where(t => !Private.Contains(t)).ToArray();
        var covered = await ScreenPrivacy.CoverAsync(screen, CoverKinds.Default, new CoverTools([], read.Length == 0 ? Reads([]) : Reads(again), Finds(card, faces)), Ct);
        return SKBitmap.Decode(covered.ScreenshotPng.ToArray());
    }

    private static ITextReader Reads(ScreenText[] lines)
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(lines);
        return reader;
    }

    private static IPictureFinder Finds(ScreenRect? card, params ScreenRect[] faces)
    {
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns([.. faces.Select(f => new FoundPicture(PictureKind.Face, f)), .. card is null ? Array.Empty<FoundPicture>() : [new FoundPicture(PictureKind.Document, card)]]);
        return finder;
    }

    // Labels are small print: 10 high, 5 a letter.
    private static ScreenText Line(string text, int x, int y)
    {
        var (letter, height) = text.Any(char.IsLower) || text.Contains('/', StringComparison.Ordinal) ? (5, 10) : (9, 14);
        var words = new List<TextPiece>();
        for (var at = 0; at < text.Length;)
        {
            var end = text.IndexOf(' ', at) is >= 0 and var space ? space : text.Length;
            words.Add(new TextPiece(at, end - at, new ScreenRect(x + (at * letter), y, (end - at) * letter, height)));
            at = end + 1;
        }

        return new ScreenText(text, new ScreenRect(x, y, text.Length * letter, height), 1, words);
    }

    private static ScreenRect Start(ScreenRect r) => new(r.X + 1, r.Y + 1, Math.Min(r.Width, 20), 1);

    // The card is magenta, which no box or label is: any of it left shows.
    private static bool IsCovered(SKBitmap picture, ScreenRect r) => !Pixels(picture, r).Any(p => p is { Red: > 60, Green: < 40, Blue: > 60 });

    private static bool IsTouched(SKBitmap picture, ScreenRect r) => Pixels(picture, r).Any(p => p != SKColors.Magenta);

    private static IEnumerable<SKColor> Pixels(SKBitmap picture, ScreenRect r) =>
        Enumerable.Range(r.X, r.Width).SelectMany(x => Enumerable.Range(r.Y, r.Height).Select(y => picture.GetPixel(x, y)));

    private static byte[] MagentaPng()
    {
        using var bitmap = new SKBitmap(1000, 700);
        bitmap.Erase(SKColors.Magenta);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
