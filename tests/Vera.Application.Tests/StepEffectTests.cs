using SkiaSharp;

using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>Whether an action had an effect, told from the readings before and after it.</summary>
public sealed class StepEffectTests
{
    private static readonly UiElement Window = new(0, "Window", "Shop", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement Field = new(1, "Edit", "Search", new ScreenRect(110, 200, 200, 20), true, "q", "");
    private static readonly UiElement Button = new(2, "Button", "Search", new ScreenRect(320, 200, 60, 20), true, "go");
    private static readonly UiElement DrawnField = DrawnBoxWindow.Box("Edit", "Search", Field.Bounds);

    [Theory]
    [InlineData("cats")]
    [InlineData("Two  CATS and a dog")]
    [InlineData("“cats”")]
    public void Typed_text_that_is_in_the_field_is_done(string shown) =>
        Typed("cats", Field, Screen(Window, Field), Screen(Window, Field with { Value = shown })).ShouldBe(Done("The text is in the field"));

    [Theory]
    [InlineData("dogs")]
    [InlineData("")]
    public void A_field_that_shows_other_text_is_not_sure(string shown) =>
        Typed("cats", Field, Screen(Window, Field), Screen(Window, Field with { Value = shown })).ShouldBe(NotSure("The field shows something else"));

    [Fact]
    public void A_field_that_cant_be_read_is_not_sure()
    {
        Typed("cats", Field, Screen(Window, Field), Screen(Window, Field with { Value = null })).ShouldBe(NotSure("VERA can't read this field"));
        Typed("cats", Field, Screen(Window, Field), Screen(Window)).ShouldBe(NotSure("VERA can't read this field"));
        Typed("cats", null, Screen(Window, Field), Screen(Window, Field)).ShouldBe(NotSure("VERA can't read this field"));
    }

    [Theory]
    [InlineData("•••••••")]
    [InlineData("***")]
    public void Dots_and_stars_hide_what_is_in_the_field(string shown) =>
        Typed("hunter22", Field, Screen(Window, Field), Screen(Window, Field with { Value = shown })).ShouldBe(NotSure("VERA can't read this field"));

    [Fact]
    public void A_secret_is_done_and_not_compared() =>
        Typed("{{secret:login}}", Field, Screen(Window, Field), Screen(Window, Field with { Value = "***" })).ShouldBe(Done("Typed, not shown here"));

    [Fact]
    public void Typing_nothing_clears_the_field()
    {
        Typed("", Field, Screen(Window, Field with { Value = "cats" }), Screen(Window, Field)).ShouldBe(Done("The field is empty"));
        Typed("", Field, Screen(Window, Field with { Value = "cats" }), Screen(Window, Field with { Value = "cats" })).ShouldBe(NotSure("The field shows something else"));
    }

    // The text may end with Enter, or the page may go on by itself.
    [Fact]
    public void Another_page_after_typing_says_more_than_a_field_that_is_gone()
    {
        var before = Screen(Window, Field, Page("https://shop.ro/"));

        Typed("cats", Field, before, Screen(Window, Page("https://cats.ro/?q=cats")), isBrowser: true).ShouldBe(Done("Opened cats.ro"));
        Typed("cats", Field, before, Screen(Window, Page("https://shop.ro/cats")) with { WindowTitle = "cats" }, isBrowser: true).ShouldBe(Done("The page changed"));
    }

    [Fact]
    public void Another_title_doesnt_hide_that_the_field_shows_something_else() =>
        Typed("cats", Field, Screen(Window, Field), Screen(Window, Field with { Value = "dogs" }) with { WindowTitle = "*Shop" })
            .ShouldBe(NotSure("The field shows something else"));

    // The address bar has the new site as soon as it is typed.
    [Fact]
    public void A_typed_address_hasnt_opened_yet()
    {
        var bar = new UiElement(1, "Edit", "Address", new ScreenRect(150, 110, 200, 20), true, "bar", "google.com");

        Typed("wikipedia.org", Field, Screen(Window, bar), Screen(Window, bar with { Value = "wikipedia.org" }), isBrowser: true).ShouldBe(NotSure("VERA can't read this field"));
    }

    [Theory]
    [InlineData("cats", 110, true, "The text is in the field")]
    [InlineData("dogs", 110, false, "The field shows something else")]
    [InlineData("cats", 340, false, "VERA can't read this field")]
    public void On_a_picture_the_text_is_read_in_the_fields_place(string shown, int x, bool done, string text)
    {
        // The window moved 50 to the right, and the field with it.
        var moved = Window with { Bounds = Window.Bounds with { X = 150 } };
        var after = Screen(moved) with { Texts = [new ScreenText(shown, new ScreenRect(x + 50, 202, 40, 16), 0.9)] };

        Typed("cats", DrawnField, Screen(Window, DrawnField), after).ShouldBe(done ? Done(text) : NotSure(text));
    }

    [Fact]
    public void On_a_picture_of_another_size_the_field_is_somewhere_else()
    {
        var bigger = Window with { Bounds = Window.Bounds with { Width = 800 } };
        var after = Screen(bigger) with { Texts = [new ScreenText("dogs", new ScreenRect(112, 202, 40, 16), 0.9)] };

        Typed("cats", DrawnField, Screen(Window, DrawnField), after).ShouldBe(NotSure("VERA can't read this field"));
    }

    [Fact]
    public void Another_site_opened() =>
        Clicked(Screen(Window, Page("https://google.com/")), Screen(Window, Page("https://en.wikipedia.org/wiki/Cat?token=1")), isBrowser: true).ShouldBe(Done("Opened en.wikipedia.org"));

    [Theory]
    [InlineData("google.com", "en.wikipedia.org", PartState.Done, "Opened en.wikipedia.org")]
    [InlineData("google.com", "login.example.com", PartState.NotSure, "Opened login.example.com instead of wikipedia.org")]
    [InlineData(null, "login.example.com", PartState.NotSure, "Opened login.example.com instead of wikipedia.org")]
    [InlineData("google.com", null, PartState.NotSure, "VERA can't read which site is open")]
    [InlineData(null, null, PartState.NotSure, "VERA can't read which site is open")]
    [InlineData("google.com", "google.com", PartState.NotSure, "Opened google.com instead of wikipedia.org")]
    [InlineData("google.com", "google.com", PartState.Failed, "Still on google.com, not on wikipedia.org", false)]
    [InlineData("en.wikipedia.org", "en.wikipedia.org", PartState.Done, "Opened en.wikipedia.org")]
    [InlineData("en.wikipedia.org", "en.wikipedia.org", PartState.NotSure, "Still on en.wikipedia.org", false)]
    [InlineData("wikipedia.org", "wikipedia.org", PartState.NotSure, "The page didn't change", false)]
    public void Going_to_a_site_ends_somewhere(string? before, string? after, PartState state, string text, bool moved = true) =>
        StepEffect.OfGoing(new TestSite("wikipedia.org"), new PlaceNow(before, "Page", true), new PlaceNow(after, "Page", true), moved)
            .ShouldBe(new StepPart(StepPartKind.Check, state, text));

    // A page of the browser's own has no address to show, but it says that it is the same one.
    [Theory]
    [InlineData("an empty page", PartState.Failed, "Still on an empty page, not on wikipedia.org")]
    [InlineData("Settings", PartState.Failed, "Still on Settings, not on wikipedia.org")]
    [InlineData(null, PartState.NotSure, "VERA can't read which site is open")]
    public void A_page_of_the_browsers_own_that_stays_is_no_site(string? stillOn, PartState state, string text)
    {
        var place = new PlaceNow(null, "New Tab", FromPage: true);

        StepEffect.OfGoing(new TestSite("wikipedia.org"), place, place, moved: false, stillOn).ShouldBe(new StepPart(StepPartKind.Check, state, text));
    }

    [Fact]
    public void A_page_of_the_browsers_own_that_changed_leaves_it_open()
    {
        var place = new PlaceNow(null, "New Tab", FromPage: true);

        StepEffect.OfGoing(new TestSite("wikipedia.org"), place, place, moved: true, "an empty page").ShouldBe(NotSure("VERA can't read which site is open"));
    }

    // An error page has the site's address as its title, a warning has words.
    [Theory]
    [InlineData("wikipedia.org", "wikipedia.org - Google Chrome", true)]
    [InlineData("wikipedia.org", "www.wikipedia.org", true)]
    [InlineData("wikipedia.org", "Privacy error - Google Chrome", false)]
    [InlineData("x.com", "x.com - Google Chrome", true)]
    [InlineData("x.com", "www.x.com - Google Chrome", true)]
    [InlineData("x.com", "Privacy error - Google Chrome", false)]
    [InlineData("192.168.0.1", "192.168.0.1 - Google Chrome", true)]
    [InlineData("192.168.0.1", "Privacy error - Google Chrome", false)]
    [InlineData("google.com", "Privacy error - Google Chrome", false)]
    [InlineData("google.com", "google.com - Google Chrome", true)]
    [InlineData("microsoft.com", "Privacy error - Personal - Microsoft\u200b Edge", false)]
    [InlineData("microsoft.com", "www.microsoft.com - Personal - Microsoft\u200b Edge", true)]
    public void An_error_page_is_told_from_a_warning_by_its_title(string site, string title, bool isError) =>
        StepEffect.OfGoing(new TestSite(site), new PlaceNow("google.com", "Google", true), new PlaceNow("chromewebdata", title, true), moved: true)
            .ShouldBe(isError ? new StepPart(StepPartKind.Check, PartState.Failed, "The page couldn't be opened") : NotSure("The browser shows a warning"));

    // It was there before the address was typed and nothing came of it, so what its title says doesn't matter.
    [Theory]
    [InlineData("Privacy error - Google Chrome")]
    [InlineData("example.com - Google Chrome")]
    public void An_error_page_that_stays_isnt_a_new_warning(string title)
    {
        var error = new PlaceNow("chromewebdata", title, true);

        StepEffect.OfGoing(new TestSite("wikipedia.org"), error, error, moved: false).ShouldBe(new StepPart(StepPartKind.Check, PartState.Failed, "The page couldn't be opened"));
        StepEffect.OfGoing(new TestSite("wikipedia.org"), error, error, moved: true).ShouldBe(NotSure("The browser shows a warning"));
    }

    // A search for a site has its name in the title too.
    [Theory]
    [InlineData("google.com", "Google", "Wikipedia", true)]
    [InlineData("google.com", "wikipedia - Google Search", "wikipedia - Google Search", false)]
    [InlineData(null, "Wikipedia", "Wikipedia", true)]
    public void Without_an_address_a_new_title_says_that_the_site_opened(string? before, string titleBefore, string title, bool opened) =>
        StepEffect.OfGoing(new TestSite("wikipedia.org"), new PlaceNow(before, titleBefore, false), new PlaceNow(null, title, false), moved: true)
            .ShouldBe(opened ? Done("Opened wikipedia.org") : NotSure("VERA can't read which site is open"));

    [Fact]
    public void A_browsers_error_page_is_no_site() =>
        Clicked(Screen(Window, Page("https://google.com/")), Screen(Window, Page("chrome-error://chromewebdata/")) with { WindowTitle = "shop.ro" }, isBrowser: true)
            .ShouldBe(Done("The page changed"));

    [Fact]
    public void A_site_that_couldnt_be_read_before_has_opened_only_with_another_title()
    {
        var (before, after) = (Screen(Window, Page(null)), Screen(Window, Page("https://shop.ro/")));

        Clicked(before, after, isBrowser: true).Text.ShouldNotContain("Opened");
        Clicked(before, after with { WindowTitle = "Cats" }, isBrowser: true).ShouldBe(Done("Opened shop.ro"));
    }

    [Fact]
    public void Another_title_is_another_page() =>
        Clicked(Screen(Window, Button), Screen(Window, Button) with { WindowTitle = "Cats" }).ShouldBe(Done("The page changed"));

    [Fact]
    public void Other_elements_are_a_change() =>
        Clicked(Screen(Window, Button), Screen(Window, Button, Field)).ShouldBe(Done("The screen changed"));

    [Fact]
    public void Another_picture_is_a_change() =>
        Clicked(Screen(Window, Button) with { ScreenshotPng = Picture() }, Screen(Window, Button) with { ScreenshotPng = Picture(new SKRect(20, 20, 200, 150)) })
            .ShouldBe(Done("The screen changed"));

    [Fact]
    public void The_same_screen_is_not_sure()
    {
        Clicked(Screen(Window, Button), Screen(Window, Button)).ShouldBe(NotSure("Nothing changed on the screen"));

        // Without both pictures there is nothing to compare.
        Clicked(Screen(Window, Button) with { ScreenshotPng = Picture() }, Screen(Window, Button)).ShouldBe(NotSure("Nothing changed on the screen"));
    }

    // As clicking "+" beside a number: only a few pixels change, too few to tell from a cursor.
    [Fact]
    public void Another_value_in_a_listed_field_is_a_change()
    {
        var quantity = Field with { Name = "Quantity", Value = "1" };
        var (before, after) = (Screen(Window, quantity, Button), Screen(Window, quantity with { Value = "2" }, Button));

        Clicked(before with { ScreenshotPng = Picture() }, after with { ScreenshotPng = Picture(new SKRect(20, 104, 26, 114)) }).ShouldBe(Done("The screen changed"));
        Clicked(before, after).ShouldBe(Done("The screen changed"));

        // Empty and no value at all are the same to the tester.
        Clicked(Screen(Window, Button), Screen(Window, Button with { Value = "" })).ShouldBe(NotSure("Nothing changed on the screen"));
    }

    // At 1280x800 a tick is far fewer pixels than what counts as another picture; on a Mac the picture can be twice as big as the window.
    [Theory]
    [InlineData("CheckBox", ElementSource.UiTree, 1)]
    [InlineData("CheckBox", ElementSource.UiTree, 2)]
    [InlineData("RadioButton", ElementSource.UiTree, 1)]
    [InlineData("CheckBox", ElementSource.Vision, 1)]
    public void A_box_that_got_its_tick_is_a_change(string role, ElementSource source, int scale)
    {
        ClickedOnly(role, source, scale, new SKRect(500, 400, 516, 416)).ShouldBe(Done("The screen changed"));
    }

    [Fact]
    public void A_drawn_box_that_got_its_tick_in_a_moved_window_is_a_change() =>
        ClickedOnly("CheckBox", ElementSource.Vision, 1, new SKRect(500, 400, 516, 416), windowMoves: 50).ShouldBe(Done("The screen changed"));

    // The mouse is over a button that was clicked, so its colour can change without anything having happened.
    [Fact]
    public void Another_colour_of_a_button_is_no_change() =>
        ClickedOnly("Button", ElementSource.UiTree, 1, new SKRect(500, 400, 516, 416)).ShouldBe(NotSure("Nothing changed on the screen"));

    [Fact]
    public void Only_the_ticked_box_itself_counts()
    {
        ClickedOnly("CheckBox", ElementSource.UiTree, 1, new SKRect(560, 400, 562, 416)).ShouldBe(NotSure("Nothing changed on the screen"));
        ClickedOnly("CheckBox", ElementSource.UiTree, 1, new SKRect(500, 400, 516, 416), grey: 245).ShouldBe(NotSure("Nothing changed on the screen"));
    }

    [Fact]
    public void A_box_outside_the_picture_is_not_compared()
    {
        var box = new UiElement(1, "CheckBox", "Agree", new ScreenRect(-50, 900, 16, 16), true, "agree");
        var (before, after) = (Screen(Window, box) with { ScreenshotPng = Picture() }, Screen(Window, box) with { ScreenshotPng = Picture(new SKRect(0, 0, 4, 4)) });

        StepEffect.Of(new ClickStep("the box"), box, before, after, isBrowser: false).ShouldBe(NotSure("Nothing changed on the screen"));
        StepEffect.Of(new ClickStep("the box"), box, before, after with { ScreenshotPng = ReadOnlyMemory<byte>.Empty }, isBrowser: false).ShouldBe(NotSure("Nothing changed on the screen"));
    }

    [Fact]
    public void A_blinking_cursor_is_no_change()
    {
        var (before, after) = (Screen(Window, Button) with { ScreenshotPng = Picture() }, Screen(Window, Button) with { ScreenshotPng = Picture(new SKRect(40, 40, 42, 58)) });
        Clicked(before, after).ShouldBe(NotSure("Nothing changed on the screen"));

        // Read as a picture, it can be a line of its own.
        var cursor = new UiElement(3, VisionRoles.ReadText, "|", new ScreenRect(140, 140, 2, 18), true, "vision:ReadText:|", "|", ElementSource.Vision);
        Clicked(before, after with { Elements = [Window, Button, cursor] }).ShouldBe(NotSure("Nothing changed on the screen"));
    }

    [Fact]
    public void A_box_the_model_drew_is_no_change() =>
        Clicked(Screen(Window, Button, DrawnBoxWindow.Box("Button", "Cart", Field.Bounds) with { Id = 3 }), Screen(Window, Button)).ShouldBe(NotSure("Nothing changed on the screen"));

    [Theory]
    [InlineData("red shoes", "red shoes")]
    [InlineData("red shoes", "ana@home.ro")]
    [InlineData("red shoes", null)]
    [InlineData("{{secret:login}}", "hunter22")]
    [InlineData("wikipedia.org", "https://wikipedia.org/wiki/Cat?token=1")]
    [InlineData("wikipedia.org", "https://shop.ro/reset?token=1")]
    public void The_typed_text_is_never_in_the_part(string typed, string? shown)
    {
        foreach (var field in new[] { Field, DrawnField, Field with { Bounds = new ScreenRect(110, 110, 200, 20) } })
        {
            foreach (var title in new[] { "Shop", $"{shown} - {typed}" })
            {
                var after = Screen(Window, field with { Value = shown }) with
                {
                    WindowTitle = title,
                    Texts = shown is null ? [] : [new ScreenText(shown, field.Bounds, 0.9)],
                };

                foreach (var now in new[] { after, after with { Elements = [Window, Field with { Name = "Other", Bounds = field.Bounds, Value = shown }] } })
                {
                    var part = Typed(typed, field, Screen(Window, field with { Value = "google.com" }), now, isBrowser: true);

                    part.Text.ShouldNotContain(typed);
                    part.Text.ShouldNotContain(shown ?? typed);
                    part.Text.ShouldNotContain("token");
                }
            }
        }
    }

    private static StepPart Typed(string text, UiElement? field, ScreenState before, ScreenState after, bool isBrowser = false) =>
        StepEffect.Of(new TypeStep(text, "the search box"), field, before, after, isBrowser);

    private static StepPart Clicked(ScreenState before, ScreenState after, bool isBrowser = false) => StepEffect.Of(new ClickStep("the button"), Button, before, after, isBrowser);

    // Clicks a 16x16 element at (500, 400) in a 1280x800 window; after it, only the pixels in "changed" are another grey.
    private static StepPart ClickedOnly(string role, ElementSource source, int scale, SKRect changed, int windowMoves = 0, byte grey = 0)
    {
        var window = Window with { Bounds = new ScreenRect(100, 100, 1280, 800) };
        var moved = window with { Bounds = window.Bounds with { X = 100 + windowMoves } };
        var element = new UiElement(1, role, "Agree", new ScreenRect(600, 500, 16, 16), true, "agree", Source: source);
        var pixels = new SKRect(changed.Left * scale, changed.Top * scale, changed.Right * scale, changed.Bottom * scale);

        // A new reading doesn't have the boxes the model drew.
        UiElement[] Listed(UiElement w) => source == ElementSource.Vision ? [w] : [w, element];
        return StepEffect.Of(
            new ClickStep("the element"), element,
            Screen(Listed(window)) with { ScreenshotPng = Picture(null, 1280 * scale, 800 * scale) },
            Screen(Listed(moved)) with { ScreenshotPng = Picture(pixels, 1280 * scale, 800 * scale, grey) },
            isBrowser: false);
    }

    private static StepPart Done(string text) => new(StepPartKind.Check, PartState.Done, text);

    private static StepPart NotSure(string text) => new(StepPartKind.Check, PartState.NotSure, text);

    private static UiElement Page(string? address) => new(5, "Document", "Page", new ScreenRect(100, 140, 400, 250), true, "page", address);

    private static ScreenState Screen(params UiElement[] elements) => new("Shop", elements, ReadOnlyMemory<byte>.Empty, []);

    private static byte[] Picture(SKRect? changed = null, int width = 400, int height = 300, byte grey = 0)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        if (changed is { } rect)
        {
            using var paint = new SKPaint { Color = new SKColor(grey, grey, grey) };
            canvas.DrawRect(rect, paint);
        }

        canvas.Flush();
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
