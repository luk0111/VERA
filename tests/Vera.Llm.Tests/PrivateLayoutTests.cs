using SkiaSharp;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>
/// Labels and their values as real screens lay them out (#31): what is private is covered wherever it stands, and the app's own words stay.
/// Found by the review of 15 Dec. All data is made up.
/// </summary>
public sealed class PrivateLayoutTests
{
    private const CoverKinds Kinds = CoverKinds.PrivateText;

    private static readonly UiElement Window = new(0, "Window", "Shop", new ScreenRect(0, 0, 900, 600), true, "window");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("Forgot password?")]
    [InlineData("Hide")]
    [InlineData("Ai uitat parola?")]
    public async Task A_link_beside_a_password_label_is_not_the_password(string link) =>
        (await VisibleAsync(("Password", 20, 40), (link, 250, 40), ("Summer2026!", 20, 66), ("Sign in", 20, 120))).ShouldBe(["Password", link, "Sign in"]);

    [Theory]
    [InlineData("Current password")]
    [InlineData("New password")]
    [InlineData("Confirmă parola")]
    [InlineData("Parola nouă")]
    public async Task A_password_label_with_a_word_before_or_after_it_is_a_label(string label) =>
        (await VisibleAsync((label, 20, 40), ("Summer2026!", 20, 66), ("Save changes", 20, 120))).ShouldBe([label, "Save changes"]);

    [Fact]
    public async Task A_table_column_of_addresses_is_covered_and_its_headers_stay() =>
        (await VisibleAsync(
            ("Name", 20, 40), ("Address", 200, 40), ("City", 500, 40),
            ("Order 1", 20, 70), ("Strada Lalelelor 5", 200, 70), ("Iasi", 500, 70),
            ("Order 2", 20, 100), ("Strada Florilor 12", 200, 100), ("Cluj", 500, 100)))
        .ShouldBe(["Name", "Address", "City", "Order 1", "Iasi", "Order 2", "Cluj"]);

    [Fact]
    public async Task A_long_address_beside_its_label_is_covered() =>
        (await VisibleAsync(("Address", 20, 40), ("Strada Lalelelor nr. 5, bloc 3, scara B, ap. 12, Bucuresti", 150, 40), ("Country", 20, 70), ("Romania", 150, 70)))
        .ShouldBe(["Address", "Country", "Romania"]);

    [Fact]
    public async Task An_address_on_several_lines_is_covered_whole() =>
        (await VisibleAsync(("Delivery address:", 20, 40), ("Strada Lalelelor 5", 20, 60), ("Bloc 3, scara B", 20, 78), ("Bucuresti", 20, 96), ("Edit", 20, 150)))
        .ShouldBe(["Delivery address:", "Edit"]);

    // The computer's menus and lists have the same words as labels.
    [Fact]
    public async Task Ordinary_words_beside_or_under_a_label_word_stay()
    {
        (await VisibleAsync(("Home", 20, 10), ("Email", 120, 10), ("Calendar", 220, 10), ("Contacts", 340, 10))).Count.ShouldBe(4);
        (await VisibleAsync(("Passwords", 20, 40), ("Payment methods", 300, 40), ("Email", 20, 70), ("Spam", 20, 96))).Count.ShouldBe(4);
        (await VisibleAsync(("Address", 20, 40), ("This field is required", 20, 66))).Count.ShouldBe(2);
        (await VisibleAsync(("Password", 20, 40), ("Must have at least 8 characters", 20, 66))).Count.ShouldBe(2);
    }

    [Fact]
    public async Task Choices_beside_a_label_word_stay()
    {
        UiElement[] choices = [Window, Control(1, "RadioButton", "Password", 20, 40), Control(2, "RadioButton", "Fingerprint", 150, 40), Control(3, "SplitButton", "Options", 20, 66)];

        (await VisibleAsync(choices, Kinds, ("Password", 20, 40), ("Fingerprint", 150, 40), ("Options", 20, 66))).Count.ShouldBe(3);
    }

    // An address misread, so it has no shape of an email any more.
    [Fact]
    public async Task A_misread_email_beside_its_label_is_covered() =>
        (await VisibleAsync(("Email", 20, 40), ("ana.popescu©example.com", 150, 40))).ShouldBe(["Email"]);

    [Fact]
    public async Task A_username_under_its_label_is_covered() =>
        (await VisibleAsync(("Username", 20, 40), ("anapop91", 20, 66), ("Keep me signed in", 20, 92))).ShouldBe(["Username", "Keep me signed in"]);

    // A field computer vision found has a name but no value: what is in it is only known from its text.
    [Theory]
    [InlineData("Username", "anapop91")]
    [InlineData("Login", "anapop91")]
    [InlineData("Delivery address", "Bucuresti")]
    public async Task What_is_typed_in_a_private_field_without_a_value_is_covered(string name, string typed)
    {
        var field = new UiElement(1, "Edit", name, new ScreenRect(20, 60, 300, 30), true, "f", null, ElementSource.Vision);

        (await VisibleAsync([Window, field], Kinds, (typed, 30, 66), ("Help", 30, 200))).ShouldBe(["Help"]);
    }

    // Its own name as a placeholder is nothing private.
    [Fact]
    public async Task An_empty_login_field_shows_its_placeholder()
    {
        var field = new UiElement(1, "Edit", "Username", new ScreenRect(20, 60, 300, 30), true, "f", null, ElementSource.Vision);

        (await VisibleAsync([Window, field], Kinds, ("Username", 30, 66))).ShouldBe(["Username"]);
    }

    [Theory]
    [InlineData("CVV", "123")]
    [InlineData("Address", "Bucuresti")]
    [InlineData("Salary", "5000")]
    [InlineData("API key", "sk-abcdef")]
    public void A_field_whose_own_name_is_a_label_is_covered(string name, string value)
    {
        var field = new UiElement(1, "Edit", name, new ScreenRect(20, 60, 300, 30), true, "f", value);

        ScreenPrivacy.Areas(new ScreenState("Shop", [Window, field], SetOfMarksTests.WhitePng(900, 600), []), []).ShouldBe([field.Bounds]);
    }

    // Notepad's page is a Document with the text as its value; a web page is one too, with its address as value and the page's controls in it.
    [Theory]
    [InlineData("Dear Ana\nsee you")]
    [InlineData("Note: call Ana")]
    public async Task Typed_covers_the_text_of_a_text_area(string value)
    {
        var page = new UiElement(1, "Document", "Text editor", new ScreenRect(0, 50, 900, 500), true, "d", value);

        (await VisibleAsync([Window, page], CoverKinds.Default | CoverKinds.Typed, ("Dear Ana", 10, 60), ("File", 10, 10))).ShouldBe(["File"]);
    }

    [Fact]
    public async Task Typed_leaves_a_web_page_visible()
    {
        var page = new UiElement(1, "Document", "Shop", new ScreenRect(0, 50, 900, 500), true, "d", "https://shop.example.com/");
        var withControls = page with { Value = "Shop" };

        (await VisibleAsync([Window, page], CoverKinds.Default | CoverKinds.Typed, ("Welcome", 10, 60))).ShouldBe(["Welcome"]);
        (await VisibleAsync([Window, withControls, Control(2, "Button", "Buy", 200, 100)], CoverKinds.Default | CoverKinds.Typed, ("Welcome", 10, 60))).ShouldBe(["Welcome"]);
    }

    private static UiElement Control(int id, string role, string name, int x, int y) => new(id, role, name, new ScreenRect(x, y, (name.Length * 8) + 4, 16), true, name);

    private static Task<IReadOnlyList<string>> VisibleAsync(params (string Text, int X, int Y)[] lines) => VisibleAsync([Window], Kinds, lines);

    // The lines still readable on the covered picture. Each is 16 high and as wide as its letters, read without word places.
    private static async Task<IReadOnlyList<string>> VisibleAsync(UiElement[] elements, CoverKinds kinds, params (string Text, int X, int Y)[] lines)
    {
        IReadOnlyList<ScreenText> read = [.. lines.Select(l => new ScreenText(l.Text, new ScreenRect(l.X, l.Y, (l.Text.Length * 8) + 4, 16), 1))];
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(read, Array.Empty<ScreenText>());
        var screen = new ScreenState("Shop", elements, SetOfMarksTests.WhitePng(900, 600), []);

        var covered = await ScreenPrivacy.CoverAsync(screen, kinds, new CoverTools([], reader), Ct);

        using var picture = SKBitmap.Decode(covered.ScreenshotPng.ToArray());
        return [.. read.Where(t => picture.GetPixel(t.Bounds.X + t.Bounds.Width - 2, t.Bounds.Y + 15) == SKColors.White).Select(t => t.Text)];
    }

    // Found by the bug test of 15 Dec.
    [Theory]
    [InlineData("PIN")]
    [InlineData("Cod PIN")]
    [InlineData("PIN code")]
    public async Task A_pin_beside_its_label_is_covered(string label) =>
        (await VisibleAsync((label, 20, 40), ("4821", 150, 40), ("Help", 20, 120))).ShouldBe([label, "Help"]);

    [Theory]
    [InlineData("Parola wifi", "casaverde")]
    [InlineData("Wi-Fi password", "casaverde")]
    [InlineData("Confir new password", "Moonlight")]
    [InlineData("Password", "correct horse battery staple")]
    [InlineData("Your temporary password is", "Moonlight")]
    public async Task A_shown_password_under_its_label_is_covered(string label, string password) =>
        (await VisibleAsync((label, 20, 40), (password, 20, 66), ("Help", 20, 160))).ShouldBe([label, "Help"]);

    [Theory]
    [InlineData("Forgot password", "Help")]
    [InlineData("Show password", "Cancel")]
    [InlineData("Password", "Keep me signed in")]
    [InlineData("Password", "Forgot your password?")]
    public async Task Links_and_buttons_around_a_password_stay(string first, string second) =>
        (await VisibleAsync((first, 20, 40), (second, 20, 66))).ShouldBe([first, second]);

    // Mail puts the code on a line of its own, large and with room around it.
    [Theory]
    [InlineData("482 913")]
    [InlineData("8549")]
    [InlineData("482-913")]
    public async Task A_code_on_a_line_after_the_word_is_covered(string code) =>
        (await VisibleAsync(("Your verification code is", 20, 40), (code, 200, 110), ("It expires in 10 minutes", 20, 180))).ShouldBe(["Your verification code is", "It expires in 10 minutes"]);

    [Fact]
    public async Task A_number_far_after_a_code_word_stays() =>
        (await VisibleAsync(("Discount code", 20, 40), ("Shoes", 20, 80), ("Shirts", 20, 120), ("Hats", 20, 160), ("1299", 20, 200))).Count.ShouldBe(5);

    [Fact]
    public async Task A_table_with_tall_rows_has_its_private_columns_covered() =>
        (await VisibleAsync(
            ("Name", 20, 20), ("Address", 180, 20), ("Salary", 500, 20),
            ("Order 1", 20, 70), ("Strada Lalelelor 5", 180, 70), ("5200", 516, 70),
            ("Order 2", 20, 120), ("Strada Florilor 12", 180, 120), ("10300", 508, 120),
            ("Order 3", 20, 170), ("-", 180, 170), ("7300", 516, 170),
            ("Order 4", 20, 220), ("Calea Victoriei 8", 180, 220), ("6100", 516, 220)))
        .ShouldBe(["Name", "Address", "Salary", "Order 1", "Order 2", "Order 3", "-", "Order 4"]);

    // Not a table: the next field's label and button stay.
    [Fact]
    public async Task A_form_with_fields_far_apart_keeps_its_other_texts() =>
        (await VisibleAsync(("Address", 20, 40), ("Strada Lalelelor 5", 20, 66), ("Delivery notes", 20, 120), ("Leave at the door", 20, 146), ("Continue to payment", 20, 200)))
        .ShouldBe(["Address", "Delivery notes", "Leave at the door", "Continue to payment"]);

    // What the picture covers must not go out as text.
    [Fact]
    public async Task A_value_covered_for_its_label_is_not_in_the_text_either()
    {
        ScreenText[] lines =
        [
            Line("Address", 20, 40), Line("Strada Lalelelor 5", 150, 40), Line("CVV", 20, 80), Line("987", 150, 80), Line("Salary", 20, 120), Line("5200", 150, 120),
            Line("AWB", 20, 160), Line("12345 678", 150, 160), Line("Total", 20, 200), Line("42 lei", 150, 200),
        ];
        UiElement[] elements = [Window, .. lines.Select((t, i) => new UiElement(i + 1, "Text", t.Text, t.Bounds, true, "t" + i, t.Text, ElementSource.Vision))];

        var text = await TextSentAsync(new ScreenState("Shop", elements, SetOfMarksTests.WhitePng(900, 600), []) { Texts = lines }, []);

        foreach (var value in new[] { "Lalelelor", "987", "5200", "12345 678" })
        {
            text.ShouldNotContain(value);
        }

        foreach (var kept in new[] { "\"Address\"", "\"CVV\"", "\"Salary\"", "\"Total\"", "42 lei" })
        {
            text.ShouldContain(kept);
        }
    }

    // In steps that act, VERA reads the text only to cover it: a nameless field is still known by the label beside it.
    [Fact]
    public async Task A_nameless_fields_value_is_hidden_for_the_label_beside_it()
    {
        UiElement[] elements =
        [
            Window, new UiElement(1, "Edit", "", new ScreenRect(150, 34, 300, 28), true, "a", "Strada Florilor 12"),
            new UiElement(2, "Edit", "", new ScreenRect(150, 74, 300, 28), true, "b", "two boxes"),
        ];

        var text = await TextSentAsync(
            new ScreenState("Shop", elements, SetOfMarksTests.WhitePng(900, 600), []),
            [Line("Address", 20, 40), Line("Strada Florilor 12", 156, 40), Line("Comments", 20, 80), Line("two boxes", 156, 80)]);

        text.ShouldNotContain("Florilor");
        text.ShouldContain("two boxes");
    }

    // Pale or tiny text in a field can't be read, but the app's list has it.
    [Fact]
    public void A_field_value_that_cant_be_read_is_hidden_for_the_label_beside_it()
    {
        UiElement[] elements =
        [
            Window, new UiElement(1, "Edit", "", new ScreenRect(150, 34, 300, 28), true, "a", "Strada Florilor 12"),
            new UiElement(2, "Edit", "", new ScreenRect(150, 74, 300, 28), true, "b", "two boxes"),
            new UiElement(3, "Text", "Strada Lalelelor 5", new ScreenRect(150, 120, 140, 16), true, "c"),
        ];

        var told = ScreenPrivacy.HideValues(elements, [Line("Address", 20, 40), Line("Comments", 20, 80), Line("Delivery address", 10, 120)], []);

        told.Select(e => e.Value ?? e.Name).ShouldBe(["Shop", "[hidden]", "two boxes", "[hidden]"]);
    }

    // A web page's table cells are list items, and so are a menu's entries.
    [Fact]
    public async Task A_web_table_is_a_table_and_a_list_is_not()
    {
        UiElement[] cells =
        [
            Window, Control(1, "ListItem", "Name", 20, 20), Control(2, "ListItem", "Address", 180, 20),
            Control(3, "ListItem", "Order 1", 20, 60), Control(4, "ListItem", "Strada Lalelelor 5", 180, 60),
        ];
        UiElement[] list = [Window, Control(1, "ListItem", "Address", 20, 20), Control(2, "ListItem", "Payment", 20, 46)];

        (await VisibleAsync(cells, Kinds, ("Name", 20, 20), ("Address", 180, 20), ("Order 1", 20, 60), ("Strada Lalelelor 5", 180, 60))).ShouldBe(["Name", "Address", "Order 1"]);
        (await VisibleAsync(list, Kinds, ("Address", 20, 20), ("Payment", 20, 46))).ShouldBe(["Address", "Payment"]);
        ScreenPrivacy.HideValues(cells, [.. cells.Skip(1).Select(c => Line(c.Name, c.Bounds.X, c.Bounds.Y))], [])
            .Select(e => e.Name).ShouldBe(["Shop", "Name", "Address", "Order 1", "[hidden]"]);
    }

    // Pure Computer Vision reads its elements off one picture and the text off another: the same line's box can be a pixel or two off.
    [Theory]
    [InlineData(1, 0)]
    [InlineData(-2, 1)]
    [InlineData(2, -2)]
    public void A_value_read_with_ocr_a_little_off_its_text_is_still_hidden(int dx, int dy)
    {
        ScreenText[] texts = [Line("Password", 20, 40), Line("Summer2026!", 20, 66), Line("Sign in", 20, 120)];
        UiElement[] elements =
        [
            Window,
            .. texts.Select((t, i) => new UiElement(
                i + 1, "ReadText", t.Text, t.Bounds with { X = t.Bounds.X + dx, Y = t.Bounds.Y + dy, Width = t.Bounds.Width + 1 }, true, $"vision:ReadText:{t.Text}", t.Text, ElementSource.Vision)),
        ];

        var told = ScreenPrivacy.HideValues(elements, texts, []);

        told.Select(e => e.Name).ShouldNotContain(n => n.Contains("Summer2026!", StringComparison.Ordinal));
        told.Select(e => e.Value).ShouldNotContain(v => v != null && v.Contains("Summer2026!", StringComparison.Ordinal));
        told.Select(e => e.Name).ShouldContain("Password");
        told.Select(e => e.Name).ShouldContain("Sign in");
    }

    [Fact]
    public async Task A_small_link_beside_a_password_label_does_not_save_the_password_under_it() =>
        (await VisibleAsync(("Password", 20, 40), ("remember me", 150, 40), ("sunshine", 20, 66))).ShouldBe(["Password"]);

    // The phone number has its own black box; the street beside it needs one too.
    [Fact]
    public void An_address_with_a_phone_number_in_it_is_covered_whole()
    {
        var address = Line("Strada Lalelelor 5, tel 0722 123 456", 150, 40) with { Words = [new TextPiece(24, 12, new ScreenRect(340, 40, 96, 16))] };

        ScreenPrivacy.Areas(new ScreenState("Shop", [Window], SetOfMarksTests.WhitePng(900, 600), []) { Texts = [Line("Address", 20, 40), address] }, []).ShouldContain(address.Bounds);
    }

    private static ScreenText Line(string text, int x, int y) => new(text, new ScreenRect(x, y, (text.Length * 8) + 4, 16), 1);

    // The message a model elsewhere gets, for a picture with the lines read on it.
    private static async Task<string> TextSentAsync(ScreenState screen, IReadOnlyList<ScreenText> read)
    {
        var client = new RecordingChatClient("""{"action":"fail","target":null,"reason":"r"}""");
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(read, Array.Empty<ScreenText>());

        await new ChatLlmClient(new PersonalDataChatClient(client, []), hideWords: [], textReader: reader)
            .DecideNextActionAsync(new TestTask("t", "t", new AppTarget("Shop", AppPlatform.Desktop, "")), screen, [], Ct);

        return client.Calls[0].Messages[1].Text;
    }
}
