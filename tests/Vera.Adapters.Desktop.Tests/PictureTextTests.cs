using Vera.Core;

namespace Vera.Adapters.Desktop.Tests;

public sealed class PictureTextTests
{
    [Fact]
    public void A_menu_bar_gives_only_the_word_clicked()
    {
        var menu = Line("View Help", 100, 6, 72, 12, ("View", new(100, 6, 24, 12)), ("Help", new(148, 6, 24, 12)));

        At([menu], 160, 12).ShouldBe(("", "Help"));
    }

    [Fact]
    public void Words_close_together_are_one_name()
    {
        var saveAs = Line("Save As", 900, 680, 44, 12, ("Save", new(900, 680, 24, 12)), ("As", new(930, 680, 14, 12)));

        At([saveAs], 905, 686).ShouldBe(("", "Save As"));
    }

    [Fact]
    public void A_click_on_a_buttons_padding_gives_its_text()
    {
        At([Line("Save", 920, 680, 28, 12)], 905, 676).ShouldBe(("", "Save"));
    }

    [Fact]
    public void The_nearest_of_two_buttons_is_the_one_clicked()
    {
        At([Line("Save", 900, 680, 28, 12), Line("Cancel", 950, 680, 40, 12)], 945, 686).ShouldBe(("", "Cancel"));
    }

    [Fact]
    public void A_spot_without_text_is_an_icon_near_the_text()
    {
        At([Line("Save", 920, 680, 28, 12)], 860, 686).ShouldBe(("IconNear", "Save"));
    }

    [Fact]
    public void Nothing_near_gives_no_name()
    {
        At([Line("Save", 920, 680, 28, 12)], 500, 300).ShouldBe(("IconNear", ""));
        At([], 5, 5).ShouldBe(("IconNear", ""));
    }

    [Fact]
    public void A_field_is_named_by_the_label_above_not_its_content()
    {
        FieldLabel([Line("Email", 20, 50, 30, 12), Line("john", 24, 78, 26, 12)], 30, 84).ShouldBe(("TextUnder", "Email"));
    }

    [Fact]
    public void A_label_on_the_left_comes_before_one_above()
    {
        FieldLabel([Line("City", 100, 70, 24, 12), Line("Name", 20, 100, 34, 12)], 120, 106).ShouldBe(("FieldNear", "Name"));
    }

    [Fact]
    public void A_field_with_only_its_own_text_is_named_by_it()
    {
        FieldLabel([Line("john", 24, 78, 26, 12)], 30, 84).ShouldBe(("FieldNear", "john"));
    }

    [Fact]
    public void Text_far_away_above_does_not_name_a_field()
    {
        FieldLabel([Line("File", 10, 60, 24, 12)], 900, 84).ShouldBe(("FieldNear", ""));
    }

    private static (string Role, string Name) At(ScreenText[] lines, int x, int y) => PictureText.At(PictureText.Pieces(lines), x, y);

    private static (string Role, string Name) FieldLabel(ScreenText[] lines, int x, int y) => PictureText.FieldLabel(PictureText.Pieces(lines), x, y);

    private static ScreenText Line(string text, int x, int y, int w, int h, params (string Word, ScreenRect Bounds)[] words) =>
        new(text, new ScreenRect(x, y, w, h), 1, words.Length == 0 ? null : TextPiece.Locate(text, words));
}
