using Microsoft.Extensions.AI;

using SkiaSharp;

using NSubstitute.ExceptionExtensions;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>Plain black boxes over private things on the picture, before it goes to a model that doesn't run on this computer (#31).</summary>
public sealed class ScreenPrivacyTests
{
    private static readonly UiElement Window = new(0, "Window", "Shop - Sign in", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement Password = new(1, "Edit", "Password", new ScreenRect(150, 150, 200, 30), true, "pw", null);
    private static readonly UiElement User = new(2, "Edit", "Username", new ScreenRect(150, 200, 200, 30), true, "user", "jane.doe");
    private static readonly UiElement Search = new(3, "Edit", "Search", new ScreenRect(150, 250, 200, 30), true, "q", "cats");
    private static readonly UiElement SignIn = new(4, "Button", "Sign in", new ScreenRect(150, 320, 100, 30), true, "go");

    private static readonly TestTask SignInTask = new("Sign in", "Signed in", new AppTarget("Shop", AppPlatform.Desktop, ""));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Password_fields_are_covered_whether_or_not_anything_is_typed()
    {
        using var picture = Covered(Screen(Window, Password, Search, SignIn));

        IsBlack(picture, Password).ShouldBeTrue();
        IsBlack(picture, Search).ShouldBeFalse();
        IsBlack(picture, SignIn).ShouldBeFalse();
    }

    [Fact]
    public void A_login_field_is_covered_once_something_is_typed_in_it()
    {
        using var typed = Covered(Screen(Window, User));
        using var empty = Covered(Screen(Window, User with { Value = "" }));

        IsBlack(typed, User).ShouldBeTrue();
        IsBlack(empty, User).ShouldBeFalse();
    }

    // A Mac screenshot has two pixels per screen point.
    [Fact]
    public void The_box_lands_on_the_field_on_a_Retina_picture()
    {
        using var picture = Covered(Screen(Window, Password) with { ScreenshotPng = SetOfMarksTests.WhitePng(800, 600) });

        picture.GetPixel(2 * (250 - 100), 2 * (152 - 100)).ShouldBe(SKColors.Black);
        picture.GetPixel(2 * (250 - 100), 2 * (178 - 100)).ShouldBe(SKColors.Black);
        picture.GetPixel(2 * (250 - 100), 2 * (215 - 100)).ShouldBe(SKColors.White);
    }

    [Fact]
    public void Nothing_private_leaves_the_picture_as_it_was()
    {
        var screen = Screen(Window, Search, SignIn);

        ScreenPrivacy.Cover(screen, []).ShouldBeSameAs(screen);
    }

    [Fact]
    public async Task A_model_elsewhere_gets_the_covered_picture_and_one_on_this_computer_the_real_one()
    {
        var screen = Screen(Window, Password, SignIn);
        var hosted = new RecordingChatClient("""{"action":"click","target":4,"reason":"r"}""");
        var local = new RecordingChatClient("""{"action":"click","target":4,"reason":"r"}""");

        await new ChatLlmClient(hosted, hideWords: [], textReader: Reads([], [])).DecideNextActionAsync(SignInTask, screen, [], Ct);
        await new ChatLlmClient(local).DecideNextActionAsync(SignInTask, screen, [], Ct);

        Sent(hosted).ShouldNotBe(Sent(local));
        Sent(hosted).ShouldBe(ModelImage.Build(ScreenPrivacy.Cover(screen, []), Vision.ImagePipeline.Default).SentPng);
    }

    // #142: the same rules that hide personal data in the text cover it on the picture.
    [Theory]
    [InlineData("Order sent to jane.doe@example.com")]
    [InlineData("Call us on 0722 123 456")]
    [InlineData("Card 4111 1111 1111 1111")]
    [InlineData("Your verification code is 482913")]
    [InlineData("IBAN RO49 AAAA 1B31 0075 9384 0000")]
    [InlineData("Signed in as Alexandra Pop")]
    public void A_text_line_with_personal_data_is_covered_whole(string line)
    {
        var text = TextLine(5, line, 150, 250);
        var plain = TextLine(6, "Item added to cart.", 150, 300);

        using var picture = Covered(Screen(Window, text, plain), hideWords: ["Alexandra"]);

        IsBlack(picture, text).ShouldBeTrue();
        IsBlack(picture, plain).ShouldBeFalse();
    }

    [Fact]
    public void An_element_with_personal_data_in_its_name_or_value_is_covered()
    {
        var sender = new UiElement(5, "ListItem", "From jane.doe@example.com", new ScreenRect(150, 250, 200, 30), true, "row");
        var phone = new UiElement(6, "Edit", "Phone", new ScreenRect(150, 300, 200, 30), true, "tel", "+40 722 123 456");

        using var picture = Covered(Screen(Window, sender, phone, SignIn));

        IsBlack(picture, sender).ShouldBeTrue();
        IsBlack(picture, phone).ShouldBeTrue();
        IsBlack(picture, SignIn).ShouldBeFalse();
    }

    // Text reading already put "[hidden]" or "[code]" in place of a login value or a code: what was there is still on the picture.
    [Theory]
    [InlineData(PersonalData.Hidden)]
    [InlineData(PersonalData.Code)]
    public void A_text_line_that_text_reading_hid_is_covered(string placeholder)
    {
        var text = TextLine(5, placeholder, 150, 250);

        using var picture = Covered(Screen(Window, text));

        IsBlack(picture, text).ShouldBeTrue();
    }

    // In a window about a password, the text isn't listed as elements; the lines read are still covered.
    [Fact]
    public void Text_read_but_not_listed_is_covered_too()
    {
        var screen = Screen(Window, Password) with { Texts = [new ScreenText("Your new password is Summer2026!", new ScreenRect(150, 250, 200, 30), 1)] };

        using var picture = Covered(screen);

        picture.GetPixel(250 - 100, 252 - 100).ShouldBe(SKColors.Black);
        picture.GetPixel(250 - 100, 278 - 100).ShouldBe(SKColors.Black);
    }

    // A panel whose name has an email would black out half the window; the lines inside it are covered one by one instead.
    [Fact]
    public void A_big_area_is_not_covered_for_its_name()
    {
        var panel = new UiElement(5, "Pane", "Inbox - jane.doe@example.com", new ScreenRect(100, 130, 400, 270), true, "inbox");

        using var picture = Covered(Screen(Window, panel));

        IsBlack(picture, panel).ShouldBeFalse();
    }

    // In steps that act, VERA reads no text; for a model elsewhere the picture's text is read anyway, only to find what to cover.
    [Fact]
    public async Task Text_not_read_yet_is_read_to_find_what_to_cover()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns([new ScreenText("Mail from jane.doe@example.com", new ScreenRect(100, 300, 400, 60), 1), new ScreenText("Inbox", new ScreenRect(100, 400, 100, 40), 1)]);
        var screen = Screen(Window, SignIn) with { ScreenshotPng = SetOfMarksTests.WhitePng(800, 600) };

        var covered = await ScreenPrivacy.CoverAsync(screen, CoverKinds.Default, new CoverTools([], reader), Ct);

        // The line is at (100, 300) in the Retina picture: (150, 250) on the screen. Near the top of its box: the white label is in the middle.
        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(300, 304).ShouldBe(SKColors.Black);
        picture.GetPixel(150, 420).ShouldBe(SKColors.White);
        covered.Texts.ShouldBeEmpty();
    }

    // Text read already is used to cover; only the covered picture is read, by the check before it is sent.
    [Fact]
    public async Task Text_read_already_is_read_only_on_the_covered_picture()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ScreenText>());
        var screen = Screen(Window, SignIn) with { Texts = [new ScreenText("Item added to cart.", new ScreenRect(150, 250, 200, 30), 1)] };

        await ScreenPrivacy.CoverAsync(screen, CoverKinds.Default, new CoverTools([], reader), Ct);

        await reader.Received(1).ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    // The check: the covered picture is read once more before it is sent, and what is still private is covered (#31).
    [Fact]
    public async Task A_private_word_the_first_covering_missed_is_covered_by_the_check()
    {
        var reader = Reads([new ScreenText("Mail", new ScreenRect(50, 150, 40, 20), 1)], [MailLine(words: true)]);

        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, SignIn), CoverKinds.Default, new CoverTools([], reader), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(195, 152).ShouldBe(SKColors.Black);
        picture.GetPixel(70, 160).ShouldBe(SKColors.White);
        await reader.Received(2).ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_clean_covered_picture_is_sent_as_it_is()
    {
        var screen = Screen(Window, Password);

        var covered = await ScreenPrivacy.CoverAsync(screen, CoverKinds.Default, new CoverTools([], Reads([], [])), Ct);

        covered.ScreenshotPng.ToArray().ShouldBe(ScreenPrivacy.Cover(screen, []).ScreenshotPng.ToArray());
    }

    // Private text is ticked, and nobody can say what is on the picture: it isn't sent (#31).
    [Fact]
    public async Task A_check_that_cant_read_stops_the_picture()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<ScreenText>>([]), _ => throw new InvalidOperationException("No OCR language."));

        await Should.ThrowAsync<PrivacyCheckUnavailableException>(() => ScreenPrivacy.CoverAsync(Screen(Window, Password), CoverKinds.Default, new CoverTools([], reader), Ct));
    }

    [Fact]
    public async Task A_stop_during_the_check_still_stops()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<ScreenText>>([]), _ => throw new OperationCanceledException());

        await Should.ThrowAsync<OperationCanceledException>(() => ScreenPrivacy.CoverAsync(Screen(Window, Password), CoverKinds.Default, new CoverTools([], reader), Ct));
    }

    [Fact]
    public async Task A_line_the_check_finds_without_words_is_covered_whole()
    {
        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, SignIn), CoverKinds.Default, new CoverTools([], Reads([], [MailLine(words: false)])), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(55, 151).ShouldBe(SKColors.Black);
    }

    // "Mail ana@example.com" at (50, 150) in the picture: (150, 250) on the screen.
    private static ScreenText MailLine(bool words) => new(
        "Mail ana@example.com",
        new ScreenRect(50, 150, 300, 20),
        1,
        words ? [new TextPiece(0, 4, new ScreenRect(50, 150, 40, 20)), new TextPiece(5, 15, new ScreenRect(95, 150, 200, 20))] : null);

    // The first read is of the window's picture, the second of the covered copy.
    private static ITextReader Reads(IReadOnlyList<ScreenText> first, IReadOnlyList<ScreenText> covered)
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(first, covered);
        return reader;
    }

    [Fact]
    public async Task Text_that_cant_be_read_stops_the_picture()
    {
        var error = await Should.ThrowAsync<PrivacyCheckUnavailableException>(() =>
            ScreenPrivacy.CoverAsync(Screen(Window, Password), CoverKinds.Default, new CoverTools([], Unreadable()), Ct));

        error.Message.ShouldContain("was not sent");
        error.Message.ShouldContain("No OCR language.");
    }

    [Fact]
    public async Task No_reader_stops_the_picture() =>
        await Should.ThrowAsync<PrivacyCheckUnavailableException>(() => ScreenPrivacy.CoverAsync(Screen(Window, Password), CoverKinds.Default, new CoverTools([]), Ct));

    [Fact]
    public async Task Text_that_cant_be_read_is_fine_when_private_text_is_unticked()
    {
        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, Password), CoverKinds.Faces, new CoverTools([], Unreadable()), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        IsBlack(picture, Password).ShouldBeFalse();
    }

    private static ITextReader Unreadable()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("No OCR language."));
        return reader;
    }

    // What to cover is the tester's choice, kind by kind.
    [Fact]
    public async Task Nothing_ticked_sends_the_picture_as_it_is()
    {
        var screen = Screen(Window, Password);
        var reader = Reads([MailLine(words: false)], []);

        var covered = await ScreenPrivacy.CoverAsync(screen, CoverKinds.None, new CoverTools([], reader), Ct);

        covered.ScreenshotPng.ToArray().ShouldBe(screen.ScreenshotPng.ToArray());
        await reader.DidNotReceive().ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Private_text_unticked_leaves_an_email_visible()
    {
        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, SignIn), CoverKinds.Faces, new CoverTools([], Reads([MailLine(words: false)], [MailLine(words: false)])), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(195, 160).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task Numbers_covers_every_line_with_a_digit()
    {
        IReadOnlyList<ScreenText> read = [new ScreenText("Total 42 lei", new ScreenRect(50, 150, 100, 20), 1), new ScreenText("Welcome", new ScreenRect(50, 200, 100, 20), 1)];

        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, SignIn), CoverKinds.Numbers, new CoverTools([], Reads(read, [])), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(70, 151).ShouldBe(SKColors.Black);
        picture.GetPixel(70, 210).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task Typed_covers_every_field_value()
    {
        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, Search, SignIn), CoverKinds.Typed, new CoverTools([], Reads([], [])), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        IsBlack(picture, Search).ShouldBeTrue();
        IsBlack(picture, SignIn).ShouldBeFalse();
    }

    // Elements computer vision found have no value: what is in a field is only known from its text.
    [Fact]
    public async Task Typed_covers_text_read_inside_a_field()
    {
        var field = Search with { Value = null };
        IReadOnlyList<ScreenText> read = [new ScreenText("Ana Pop", new ScreenRect(60, 155, 60, 18), 1), new ScreenText("Outside", new ScreenRect(60, 20, 60, 18), 1)];

        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, field), CoverKinds.Typed, new CoverTools([], Reads(read, [])), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(80, 156).ShouldBe(SKColors.Black);
        picture.GetPixel(80, 28).ShouldBe(SKColors.White);
    }

    // Text recognition often reads a label and its value as two lines: beside each other, or one under the other.
    [Theory]
    [InlineData(150, 40)]
    [InlineData(20, 64)]
    public async Task A_value_read_as_its_own_line_is_private(int x, int y)
    {
        using var picture = await PictureWithAsync(("Address:", 20, 40), ("Str. Lalelelor 5", x, y));

        picture.GetPixel(x + 90, y + 8).ShouldBe(SKColors.Black);
        picture.GetPixel(60, 48).ShouldBe(SKColors.White);
    }

    // The value beside the label is covered already, so what is under the label isn't its value: in the first pass, and in the check, which reads "[email]" there.
    [Fact]
    public async Task Text_under_a_label_whose_value_is_covered_stays_visible()
    {
        var label = new ScreenText("Email", new ScreenRect(20, 40, 60, 16), 1);
        var under = new ScreenText("Save changes", new ScreenRect(20, 66, 120, 16), 1);

        var covered = await ScreenPrivacy.CoverPictureAsync(
            SetOfMarksTests.WhitePng(400, 200), CoverKinds.Default,
            new CoverTools([], Reads(
                [label, new ScreenText("ana@example.com", new ScreenRect(150, 40, 120, 16), 1), under],
                [label, new ScreenText(PersonalData.Email, new ScreenRect(150, 40, 50, 16), 1), under])), Ct);

        using var picture = SKBitmap.Decode(covered.ToArray());
        picture.GetPixel(250, 41).ShouldBe(SKColors.Black);
        picture.GetPixel(110, 74).ShouldBe(SKColors.White);
    }

    // The check knows the app's buttons too.
    [Fact]
    public async Task The_check_leaves_a_button_under_a_label_visible()
    {
        IReadOnlyList<ScreenText> again = [new ScreenText("Password", new ScreenRect(50, 196, 80, 16), 1), new ScreenText("Sign in", new ScreenRect(60, 226, 60, 16), 1)];

        var covered = await ScreenPrivacy.CoverAsync(Screen(Window, SignIn), CoverKinds.Default, new CoverTools([], Reads([], again)), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        IsBlack(picture, SignIn).ShouldBeFalse();
        picture.GetPixel(110, 227).ShouldBe(SKColors.White);
    }

    // Rounded corners must not show a corner of what is under them.
    [Fact]
    public void A_rounded_box_still_covers_all_of_what_it_covers()
    {
        using var picture = Covered(Screen(Window, Password));

        for (var (x, y) = (50, 50); x < 250; x++)
        {
            picture.GetPixel(x, y).Red.ShouldBeLessThan((byte)130);
            picture.GetPixel(x, y + 29).Red.ShouldBeLessThan((byte)130);
        }

        picture.GetPixel(47, 47).ShouldBe(SKColors.White);
    }

    // "Strada Lalelelor 5" is three words: one box, not three with white lines between them.
    [Fact]
    public void Private_words_beside_each_other_get_one_box()
    {
        var line = WithWords("Adresa: Strada Lalelelor 5", 120, 200);
        using var picture = Covered(Screen(Window) with { Texts = [line] });

        var (first, last) = (Word(line, "Strada"), Word(line, "5"));
        Enumerable.Range(first.X, last.X + last.Width - first.X).ShouldAllBe(x => picture.GetPixel(x - 100, first.Y - 100).Red < 130);
    }

    // What is said twice ("[hidden]" under "[password]") can't be read.
    [Fact]
    public void A_box_inside_another_says_nothing_of_its_own()
    {
        ScreenPrivacy.Tidy([(new ScreenRect(10, 10, 200, 100), "[document]"), (new ScreenRect(20, 20, 50, 20), "[ID]")]).ShouldBe([(new ScreenRect(10, 10, 200, 100), "[document]")]);
        ScreenPrivacy.Tidy([(new ScreenRect(10, 10, 100, 24), "[hidden]"), (new ScreenRect(10, 12, 90, 20), "[ID]")]).ShouldBe([(new ScreenRect(10, 10, 100, 24), "[ID]")]);
        ScreenPrivacy.Tidy([(new ScreenRect(10, 10, 100, 20), "[email]"), (new ScreenRect(300, 10, 100, 20), "[phone]")]).Count.ShouldBe(2);
    }

    // Two boxes lying on each other write over each other; but one around both must not hide much more than they did.
    [Fact]
    public void Boxes_that_lie_on_each_other_become_one_unless_that_hides_much_more()
    {
        ScreenPrivacy.Tidy([(new ScreenRect(475, 290, 165, 18), "[hidden]"), (new ScreenRect(500, 285, 147, 55), "[code]")]).ShouldBe([(new ScreenRect(475, 285, 172, 55), "[code]")]);
        ScreenPrivacy.Tidy([(new ScreenRect(0, 0, 400, 20), "[hidden]"), (new ScreenRect(0, 10, 20, 300), "[code]")]).Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_face_is_covered_when_faces_are_ticked()
    {
        using var picture = await PictureWithFoundAsync(CoverKinds.Default, Finds(new FoundPicture(PictureKind.Face, new ScreenRect(20, 20, 40, 40))));

        picture.GetPixel(40, 21).ShouldBe(SKColors.Black);
        picture.GetPixel(100, 80).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task A_face_is_left_when_faces_are_unticked()
    {
        var finder = Finds(new FoundPicture(PictureKind.Face, new ScreenRect(20, 20, 40, 40)));

        using var picture = await PictureWithFoundAsync(CoverKinds.PrivateText, finder);

        picture.GetPixel(40, 21).ShouldBe(SKColors.White);
        await finder.DidNotReceive().FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Only_the_ticked_picture_kinds_are_covered()
    {
        var finder = Finds(new FoundPicture(PictureKind.Face, new ScreenRect(20, 20, 40, 40)), new FoundPicture(PictureKind.Code, new ScreenRect(100, 20, 40, 40)),
            new FoundPicture(PictureKind.Document, new ScreenRect(150, 20, 40, 40)));

        using var picture = await PictureWithFoundAsync(CoverKinds.Codes, finder);

        picture.GetPixel(40, 21).ShouldBe(SKColors.White);
        picture.GetPixel(120, 21).ShouldBe(SKColors.Black);
        picture.GetPixel(170, 21).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task A_finder_box_lands_right_on_a_retina_picture()
    {
        var window = Window with { Bounds = new ScreenRect(100, 100, 200, 100) };
        var screen = new ScreenState("Shop", [window, SignIn], SetOfMarksTests.WhitePng(400, 200), []);
        var finder = Finds(new FoundPicture(PictureKind.Face, new ScreenRect(80, 80, 40, 40)));

        var covered = await ScreenPrivacy.CoverAsync(screen, CoverKinds.Faces, new CoverTools([], Pictures: finder), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(82, 82).ShouldBe(SKColors.Black);
        picture.GetPixel(118, 118).ShouldBe(SKColors.Black);
        picture.GetPixel(60, 60).ShouldBe(SKColors.White);
        picture.GetPixel(140, 140).ShouldBe(SKColors.White);
    }

    // Faces can't be promised, only looked for: the text is still covered, and the picture goes.
    [Fact]
    public async Task A_finder_that_fails_still_covers_the_text()
    {
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<FoundPicture>>(new InvalidOperationException("no face detector")));

        using var picture = await PictureWithFoundAsync(CoverKinds.Default, finder, new ScreenText("ana@example.com", new ScreenRect(20, 60, 120, 16), 1));

        picture.GetPixel(130, 61).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task A_stop_during_the_finder_still_stops()
    {
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<FoundPicture>>(new OperationCanceledException()));

        await Should.ThrowAsync<OperationCanceledException>(() => PictureWithFoundAsync(CoverKinds.Default, finder));
    }

    // A photo the app draws itself isn't in its list, and one in the list can have few colours. A small image is an icon on a button.
    [Fact]
    public async Task Photos_covers_a_photo_and_image_elements()
    {
        using var bitmap = new SKBitmap(400, 300);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            PhotoAreasTests.Noise(canvas, 200, 160, 100, 100);
        }

        using var image = SKImage.FromBitmap(bitmap);
        var listed = new UiElement(7, "Image", "Avatar", new ScreenRect(120, 120, 60, 60), true, "img");
        var icon = new UiElement(8, "Image", "Gear", new ScreenRect(250, 120, 20, 20), true, "icon");
        var screen = Screen(Window, listed, icon) with { ScreenshotPng = image.Encode(SKEncodedImageFormat.Png, 100).ToArray() };

        var covered = await ScreenPrivacy.CoverAsync(screen, CoverKinds.Photos, new CoverTools([]), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        IsBlack(picture, listed).ShouldBeTrue();
        IsBlack(picture, icon).ShouldBeFalse();
        picture.GetPixel(250, 170).ShouldBe(SKColors.Black);
        picture.GetPixel(250, 250).ShouldBe(SKColors.Black);
        picture.GetPixel(350, 200).ShouldBe(SKColors.White);
    }

    private static IPictureFinder Finds(params FoundPicture[] found)
    {
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(found);
        return finder;
    }

    private static async Task<SKBitmap> PictureWithFoundAsync(CoverKinds kinds, IPictureFinder finder, params ScreenText[] read) =>
        SKBitmap.Decode((await ScreenPrivacy.CoverPictureAsync(SetOfMarksTests.WhitePng(200, 100), kinds, new CoverTools([], Reads(read, []), finder), Ct)).ToArray());

    // An empty password field reads as nothing: the next text is the button further down, or another label.
    [Fact]
    public async Task A_button_under_an_empty_field_stays_visible()
    {
        using var picture = await PictureWithAsync(("Email", 20, 10), ("Password", 20, 34), ("Log in now", 20, 120));

        picture.GetPixel(110, 42).ShouldBe(SKColors.White);
        picture.GetPixel(110, 128).ShouldBe(SKColors.White);
    }

    // The box says what it covers, so the model can speak of "the line with [email]"; a low one has no room for it.
    [Theory]
    [InlineData(14, true)]
    [InlineData(2, false)]
    public async Task A_box_says_what_it_covers(int height, bool labelled)
    {
        var read = new ScreenText("ana@example.com", new ScreenRect(10, 40, 150, height), 1);

        var covered = await ScreenPrivacy.CoverPictureAsync(SetOfMarksTests.WhitePng(200, 100), CoverKinds.Default, new CoverTools([], Reads([read], [])), Ct);

        using var picture = SKBitmap.Decode(covered.ToArray());
        var written = Enumerable.Range(10, 150).Any(x => Enumerable.Range(40, height).Any(y => picture.GetPixel(x, y) != SKColors.Black));
        written.ShouldBe(labelled);
    }

    // Each line is 120 x 16, read without word places.
    private static async Task<SKBitmap> PictureWithAsync(params (string Text, int X, int Y)[] lines)
    {
        IReadOnlyList<ScreenText> read = [.. lines.Select(l => new ScreenText(l.Text, new ScreenRect(l.X, l.Y, 120, 16), 1))];
        var covered = await ScreenPrivacy.CoverPictureAsync(SetOfMarksTests.WhitePng(400, 200), CoverKinds.Default, new CoverTools([], Reads(read, [])), Ct);
        return SKBitmap.Decode(covered.ToArray());
    }

    // Computer vision sends the window's picture before anything is known about it but its text.
    [Fact]
    public async Task A_picture_without_elements_is_covered_from_its_text()
    {
        var png = SetOfMarksTests.WhitePng(200, 100);

        var covered = await ScreenPrivacy.CoverPictureAsync(
            png, CoverKinds.Default, new CoverTools([], Reads([new ScreenText("Write to ana@example.com", new ScreenRect(10, 40, 150, 14), 1)], [])), Ct);

        using var picture = SKBitmap.Decode(covered.ToArray());
        picture.GetPixel(60, 47).ShouldBe(SKColors.Black);
        picture.GetPixel(60, 80).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task A_picture_without_elements_is_checked_too()
    {
        var png = SetOfMarksTests.WhitePng(200, 100);

        var covered = await ScreenPrivacy.CoverPictureAsync(
            png, CoverKinds.Default, new CoverTools([], Reads([], [new ScreenText("Write to ana@example.com", new ScreenRect(10, 40, 150, 14), 1)])), Ct);

        using var picture = SKBitmap.Decode(covered.ToArray());
        picture.GetPixel(60, 47).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task A_screen_without_elements_is_covered_as_a_picture()
    {
        var screen = new ScreenState("Game", [], SetOfMarksTests.WhitePng(200, 100), []);

        var covered = await ScreenPrivacy.CoverAsync(
            screen, CoverKinds.Default, new CoverTools([], Reads([new ScreenText("ana@example.com", new ScreenRect(10, 40, 150, 14), 1)], [])), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        picture.GetPixel(60, 47).ShouldBe(SKColors.Black);
        covered.Elements.ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_a_model_elsewhere_has_the_text_read()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ScreenText>());

        await new ChatLlmClient(new RecordingChatClient("""{"action":"click","target":4,"reason":"r"}"""), textReader: reader)
            .DecideNextActionAsync(SignInTask, Screen(Window, SignIn), [], Ct);
        await reader.DidNotReceive().ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());

        await new ChatLlmClient(new RecordingChatClient("""{"action":"click","target":4,"reason":"r"}"""), hideWords: [], textReader: reader)
            .DecideNextActionAsync(SignInTask, Screen(Window, SignIn), [], Ct);

        // The window's picture, then the covered copy before it is sent.
        await reader.Received(2).ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    // Text recognition boxes hug the letters: the edges of the first letter and of low letters showed past them.
    [Fact]
    public void A_box_reaches_a_little_past_what_it_covers()
    {
        var text = TextLine(5, "jane.doe@example.com", 150, 250);

        using var picture = Covered(Screen(Window, text));

        picture.GetPixel(150 - 100 - 2, 265 - 100).ShouldBe(SKColors.Black);
        picture.GetPixel(150 + 200 - 100 + 1, 265 - 100).ShouldBe(SKColors.Black);
        picture.GetPixel(250 - 100, 250 - 100 - 2).ShouldBe(SKColors.Black);
        picture.GetPixel(250 - 100, 250 + 30 - 100 + 1).ShouldBe(SKColors.Black);
        picture.GetPixel(150 - 100 - 6, 265 - 100).ShouldBe(SKColors.White);
    }

    // The model gets only its share of the elements, but a password field past that share is still on the picture.
    [Fact]
    public async Task Fields_past_the_models_share_of_elements_are_covered_too()
    {
        var chat = new RecordingChatClient("""{"action":"click","target":1,"reason":"r"}""");

        await new ChatLlmClient(chat, maxElements: 1, hideWords: [], textReader: Reads([], [])).DecideNextActionAsync(SignInTask, Screen(Window, SignIn with { Id = 1 }, Password with { Id = 2 }), [], Ct);

        using var sent = SKBitmap.Decode(Sent(chat));
        IsBlack(sent, Password).ShouldBeTrue();
    }

    // A message box named like a login field ("Email message") isn't a login field: blacking it out whole would hide the page.
    // Lines in it with personal data are still covered one by one.
    [Fact]
    public void A_big_text_area_is_not_covered_whole_for_a_login_like_name()
    {
        var body = new UiElement(5, "Edit", "Email message", new ScreenRect(100, 130, 400, 270), true, "body", "Hi team, the release is on Friday.");

        using var picture = Covered(Screen(Window, body));

        IsBlack(picture, body).ShouldBeFalse();
    }

    // Windows at 150%: the picture has 1.5 pixels per screen pixel.
    [Fact]
    public void The_box_lands_on_the_field_at_150_percent()
    {
        using var picture = Covered(Screen(Window, Password) with { ScreenshotPng = SetOfMarksTests.WhitePng(600, 450) });

        picture.GetPixel((int)(1.5 * (250 - 100)), (int)(1.5 * (152 - 100))).ShouldBe(SKColors.Black);
        picture.GetPixel((int)(1.5 * (250 - 100)), (int)(1.5 * (178 - 100))).ShouldBe(SKColors.Black);
        picture.GetPixel((int)(1.5 * (250 - 100)), (int)(1.5 * (215 - 100))).ShouldBe(SKColors.White);
    }

    // A hide word is a whole word: "Ana" is hidden, "Banana" isn't.
    [Fact]
    public void A_hide_word_inside_another_word_is_not_covered()
    {
        var fruit = TextLine(5, "Banana bread", 150, 250);
        var name = TextLine(6, "Signed in as Ana", 150, 300);

        using var picture = Covered(Screen(Window, fruit, name), hideWords: ["Ana"]);

        IsBlack(picture, fruit).ShouldBeFalse();
        IsBlack(picture, name).ShouldBeTrue();
    }

    // The tester asked for it: "Contul de iban" and "codul" stay readable, only the numbers are covered.
    [Fact]
    public void Only_the_private_words_of_a_line_are_covered()
    {
        var line = IbanLine();
        var screen = Screen(Window, SignIn) with { Texts = [line] };

        var areas = ScreenPrivacy.Areas(screen, []);

        areas.ShouldBe([Word(line, "347828428"), Word(line, "3723")]);
    }

    // Text reading lists the line as an element too; that copy doesn't cover the whole line again.
    [Fact]
    public void A_listed_line_with_word_places_is_covered_by_its_words()
    {
        var line = IbanLine();
        var listed = new UiElement(5, TextLines.Role, line.Text, line.Bounds, true, $"Text:{line.Text}", line.Text, ElementSource.Vision);

        var areas = ScreenPrivacy.Areas(Screen(Window, SignIn, listed) with { Texts = [line] }, []);

        areas.ShouldBe([Word(line, "347828428"), Word(line, "3723")]);
    }

    [Fact]
    public void A_line_without_word_places_is_covered_whole()
    {
        var line = IbanLine() with { Words = null };

        ScreenPrivacy.Areas(Screen(Window, SignIn) with { Texts = [line] }, []).ShouldBe([line.Bounds]);
    }

    // An email the reader split around its @ ("ana @example.com") is covered across both words.
    [Fact]
    public void A_private_part_over_two_words_covers_both()
    {
        const string text = "Write to ana @example.com today";
        var line = WithWords(text, 150, 250);

        var areas = ScreenPrivacy.Areas(Screen(Window, SignIn) with { Texts = [line] }, []);

        areas.ShouldBe([Word(line, "ana"), Word(line, "@example.com")]);
    }

    [Fact]
    public void A_picture_covers_the_number_and_leaves_the_words_around_it()
    {
        var line = IbanLine();
        using var picture = Covered(Screen(Window, SignIn) with { Texts = [line] });

        var iban = Word(line, "iban");
        var number = Word(line, "347828428");
        picture.GetPixel(iban.X + (iban.Width / 2) - Window.Bounds.X, iban.Y + (iban.Height / 2) - Window.Bounds.Y).ShouldNotBe(SKColors.Black);
        picture.GetPixel(number.X + (number.Width / 2) - Window.Bounds.X, number.Y + 1 - Window.Bounds.Y).ShouldBe(SKColors.Black);
    }

    private static ScreenText IbanLine() => WithWords("Contul de iban 347828428 fa fii emis cu codul 3723", 110, 250);

    // Each character 6 pixels wide, words separated by one space.
    private static ScreenText WithWords(string text, int x, int y)
    {
        var words = new List<TextPiece>();
        var start = 0;
        foreach (var word in text.Split(' '))
        {
            words.Add(new TextPiece(start, word.Length, new ScreenRect(x + (start * 6), y, word.Length * 6, 14)));
            start += word.Length + 1;
        }

        return new ScreenText(text, new ScreenRect(x, y, text.Length * 6, 14), 1, words);
    }

    private static ScreenRect Word(ScreenText line, string word) =>
        line.Words!.Single(w => line.Text.Substring(w.Start, w.Length) == word).Bounds;

    private static byte[] Sent(RecordingChatClient chat) => chat.Calls[0].Messages[^1].Contents.OfType<DataContent>().Single().Data.ToArray();

    private static ScreenState Screen(params UiElement[] elements) => new(elements[0].Name, elements, SetOfMarksTests.WhitePng(400, 300), []);

    private static SKBitmap Covered(ScreenState screen, string[]? hideWords = null) => SKBitmap.Decode(ScreenPrivacy.Cover(screen, hideWords ?? []).ScreenshotPng.ToArray());

    private static UiElement TextLine(int id, string text, int x, int y) =>
        new(id, TextLines.Role, text, new ScreenRect(x, y, 200, 30), true, $"Text:{text}", text, ElementSource.Vision);

    // The centre of the element, in the picture of the window.
    // Near the bottom edge: the box's label is written in the middle.
    private static bool IsBlack(SKBitmap picture, UiElement e) =>
        picture.GetPixel(e.Bounds.X + (e.Bounds.Width / 2) - Window.Bounds.X, e.Bounds.Y + e.Bounds.Height - 4 - Window.Bounds.Y) == SKColors.Black;
}
