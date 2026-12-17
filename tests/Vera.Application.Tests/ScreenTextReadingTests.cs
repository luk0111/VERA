using SkiaSharp;

using Vera.Core;

namespace Vera.Application.Tests;

public sealed class ScreenTextReadingTests
{
    // The window is at (100, 50) on the screen; its screenshot is 400x300, the same size.
    private static readonly UiElement Window = new(0, "Window", "Shop - Cart", new ScreenRect(100, 50, 400, 300), true, "window");
    private static readonly UiElement LogIn = new(1, "Button", "Log in", new ScreenRect(120, 70, 80, 30), true, "login");

    private readonly ITextReader _reader = Substitute.For<ITextReader>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lines_join_the_list_after_the_elements_in_screen_space()
    {
        ReaderSees(new ScreenText("Item added to cart.", new ScreenRect(20, 100, 200, 16), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        var line = screen.Elements[^1];
        line.ShouldBe(new UiElement(2, TextLines.Role, "Item added to cart.", new ScreenRect(120, 150, 200, 16), true, "Text:Item added to cart.",
            "Item added to cart.", ElementSource.Vision));
        TextLines.Is(line).ShouldBeTrue();
        screen.Texts.ShouldHaveSingleItem().Bounds.ShouldBe(new ScreenRect(120, 150, 200, 16));
    }

    [Fact]
    public async Task Lines_that_are_already_the_elements_are_only_kept_as_text()
    {
        // Read with OCR in Pure Computer Vision, the window's elements are its lines already.
        ReaderSees(new ScreenText("Item added to cart.", new ScreenRect(20, 100, 200, 16), 0.9));
        var screen = Screen(400);

        var read = await ScreenTextReading.AddAsync(_reader, screen, Ct, listLines: false);

        read.Elements.ShouldBe(screen.Elements);
        read.Elements.ShouldNotContain(e => e.Role == TextLines.Role);
        read.Texts.ShouldHaveSingleItem().Bounds.ShouldBe(new ScreenRect(120, 150, 200, 16));
    }

    [Fact]
    public async Task A_line_that_is_a_buttons_own_label_is_not_listed_twice()
    {
        ReaderSees(new ScreenText("Log in", new ScreenRect(30, 25, 40, 14), 0.9), new ScreenText("Need help?", new ScreenRect(20, 200, 120, 14), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        screen.Elements.Skip(1).Select(e => e.Name).ShouldBe(["Log in", "Need help?"]);
        screen.Texts.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_screenshot_bigger_than_the_window_is_scaled_to_it()
    {
        // A Retina screenshot: twice the window's size.
        ReaderSees(new ScreenText("Total: 42 lei", new ScreenRect(40, 200, 200, 32), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(800), Ct);

        screen.Elements[^1].Bounds.ShouldBe(new ScreenRect(120, 150, 100, 16));
    }

    [Fact]
    public async Task Without_a_reader_or_when_reading_fails_the_screen_is_as_it_was()
    {
        var screen = Screen(400);
        (await ScreenTextReading.AddAsync(null, screen, Ct)).ShouldBeSameAs(screen);

        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<ScreenText>>(new InvalidOperationException("No OCR language is installed.")));
        (await ScreenTextReading.AddAsync(_reader, screen, Ct)).ShouldBeSameAs(screen);
    }

    [Fact]
    public async Task A_window_without_elements_or_a_screenshot_is_not_read()
    {
        await ScreenTextReading.AddAsync(_reader, new ScreenState("Shop", [Window, LogIn], ReadOnlyMemory<byte>.Empty, []), Ct);
        await ScreenTextReading.AddAsync(_reader, new ScreenState("Shop", [], Png(400, 300), []), Ct);

        await _reader.DidNotReceiveWithAnyArgs().ReadAsync(default, Ct);
    }

    // Text recognition reads a shown password too, and doesn't know which text is typed in which field (found 24 Nov).
    // When a window involves a password, its text stays on this computer: it isn't listed for the model. All names and passwords here are made up.
    [Theory]
    [InlineData("Password")]
    [InlineData("Forgot your password?")]
    [InlineData("Your new password is Summer2026!")]
    [InlineData("Pass word")]
    [InlineData("Parolă")]
    [InlineData("Introduceți parola")]
    [InlineData("PIN")]
    public async Task Text_about_a_password_keeps_all_the_text_off_the_list(string line)
    {
        ReaderSees(Line(line, 100), Line("Summer2026!", 200), Line("janed123", 300));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        screen.Elements.ShouldNotContain(e => TextLines.Is(e));
        ScreenTextReading.KeptBack(screen).ShouldBeTrue();
        screen.Texts.Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("Sign in - Example")]
    [InlineData("Log in | Bank")]
    [InlineData("Autentificare")]
    public async Task A_sign_in_page_keeps_its_text_off_the_list_even_without_the_word_password(string title)
    {
        ReaderSees(Line("Summer2026!", 200));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400) with { WindowTitle = title }, Ct);

        screen.Elements.ShouldNotContain(e => TextLines.Is(e));
    }

    [Fact]
    public async Task A_shown_password_whose_field_lost_its_mark_is_caught_by_its_name()
    {
        ReaderSees(Line("Summer2026!", 200));
        var field = new UiElement(2, "Edit", "Password", new ScreenRect(110, 240, 200, 30), true, "p");

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400) with { Elements = [Window, LogIn, field] }, Ct);

        screen.Elements.ShouldNotContain(e => TextLines.Is(e));
    }

    [Fact]
    public async Task An_ordinary_shop_page_keeps_its_text()
    {
        ReaderSees(Line("LOG IN", 100), Line("WASHED ZIP CARDIGAN", 150), Line("199.90 LEI", 200), Line("Pinboards", 250));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400) with { WindowTitle = "Cart - ZARA Romania" }, Ct);

        screen.Elements.Where(TextLines.Is).Select(e => e.Name).ShouldBe(["LOG IN", "WASHED ZIP CARDIGAN", "199.90 LEI", "Pinboards"]);
        ScreenTextReading.KeptBack(screen).ShouldBeFalse();
    }

    [Fact]
    public async Task The_username_under_or_beside_its_label_is_hidden()
    {
        ReaderSees(
            new ScreenText("Username", new ScreenRect(60, 100, 120, 20), 1), new ScreenText("janed 123", new ScreenRect(60, 135, 120, 20), 1),
            new ScreenText("E-mail:", new ScreenRect(60, 180, 120, 20), 1), new ScreenText("janed", new ScreenRect(200, 180, 120, 20), 1),
            new ScreenText("Orders", new ScreenRect(60, 260, 120, 20), 1));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        screen.Elements.Where(TextLines.Is).Select(e => e.Name).ShouldBe(["Username", "[hidden]", "E-mail:", "[hidden]", "Orders"]);
        screen.Elements.Where(TextLines.Is).ShouldAllBe(e => e.Value == e.Name);
    }

    [Fact]
    public async Task Text_inside_a_login_field_is_hidden()
    {
        // The field is in screen space; the line in the picture's pixels, inside it once the window corner (100, 50) is added.
        ReaderSees(Line("janed123", 160), Line("Orders", 280));
        var field = new UiElement(2, "Edit", "Username", new ScreenRect(110, 200, 300, 40), true, "u");

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400) with { Elements = [Window, LogIn, field] }, Ct);

        screen.Elements.Where(TextLines.Is).Select(e => e.Name).ShouldBe(["[hidden]", "Orders"]);
    }

    [Fact]
    public async Task A_code_on_its_own_line_after_the_word_code_is_hidden_but_a_price_is_not()
    {
        ReaderSees(Line("Your verification code", 100), Line("8549", 140), Line("1299 lei", 180));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        screen.Elements.Where(TextLines.Is).Select(e => e.Name).ShouldBe(["Your verification code", "[code]", "1299 lei"]);
    }

    // Every line here is a button's own label, so none is listed: that isn't text kept back for a password.
    [Fact]
    public async Task Text_that_only_repeats_labels_is_not_called_kept_back()
    {
        ReaderSees(new ScreenText("Log in", new ScreenRect(30, 25, 40, 14), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        screen.Elements.ShouldNotContain(e => TextLines.Is(e));
        ScreenTextReading.KeptBack(screen).ShouldBeFalse();
    }

    // Adapters may skip numbers; a text line must never take one an element already has.
    [Fact]
    public async Task Text_lines_get_numbers_after_the_highest_one()
    {
        ReaderSees(Line("Item added to cart.", 200));
        var far = LogIn with { Id = 9 };

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400) with { Elements = [Window, far] }, Ct);

        screen.Elements[^1].Id.ShouldBe(10);
    }

    private static ScreenText Line(string text, int y) => new(text, new ScreenRect(20, y, 120, 20), 1);

    private void ReaderSees(params ScreenText[] lines) =>
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(lines);

    private static ScreenState Screen(int screenshotWidth) => new("Shop - Cart", [Window, LogIn], Png(screenshotWidth, screenshotWidth * 3 / 4), []);

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
