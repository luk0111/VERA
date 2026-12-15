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
}
