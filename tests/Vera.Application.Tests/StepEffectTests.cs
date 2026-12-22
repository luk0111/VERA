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

    private static StepPart Done(string text) => new(StepPartKind.Check, PartState.Done, text);

    private static StepPart NotSure(string text) => new(StepPartKind.Check, PartState.NotSure, text);

    private static UiElement Page(string? address) => new(5, "Document", "Page", new ScreenRect(100, 140, 400, 250), true, "page", address);

    private static ScreenState Screen(params UiElement[] elements) => new("Shop", elements, ReadOnlyMemory<byte>.Empty, []);

    private static byte[] Picture(SKRect? black = null)
    {
        using var bitmap = new SKBitmap(400, 300);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        if (black is { } rect)
        {
            using var paint = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(rect, paint);
        }

        canvas.Flush();
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
