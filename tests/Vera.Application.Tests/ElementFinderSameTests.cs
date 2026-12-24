using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class ElementFinderSameTests
{
    [Fact]
    public void The_second_of_two_OK_buttons_is_still_found_when_the_first_is_gone()
    {
        var second = new UiElement(2, "Button", "OK", new ScreenRect(100, 300, 60, 20), true, "Button:OK#2", Occurrence: 2);

        // In the new reading the first OK is gone, so this one is numbered and counted first.
        var now = ElementFinder.Same([new UiElement(0, "Window", "Dialog", new ScreenRect(0, 0, 1000, 800), true, "window"), second with { Id = 1, Locator = "Button:OK", Occurrence = 1 }], second);

        now.ShouldNotBeNull().Id.ShouldBe(1);
    }

    [Fact]
    public void Of_two_OK_buttons_the_nearest_to_where_it_was_is_the_same_one()
    {
        var second = new UiElement(2, "Button", "OK", new ScreenRect(100, 300, 60, 20), true, "Button:OK#2", Occurrence: 2);
        UiElement[] now =
        [
            new(0, "Window", "Dialog", new ScreenRect(0, 0, 1000, 800), true, "window"),
            new(1, "Button", "OK", new ScreenRect(100, 110, 60, 20), true, "Button:OK"),
            new(2, "Button", "OK", new ScreenRect(100, 310, 60, 20), true, "Button:OK#2", Occurrence: 2),
        ];

        ElementFinder.Same(now, second).ShouldNotBeNull().Id.ShouldBe(2);
    }

    [Fact]
    public void A_link_whose_name_ends_in_a_number_is_still_found_when_the_one_above_is_gone()
    {
        var second = new UiElement(2, "Hyperlink", "Issue #42", new ScreenRect(100, 300, 60, 20), true, "Hyperlink:Issue #42#2", Occurrence: 2);

        var now = ElementFinder.Same(
            [new UiElement(0, "Window", "Issues", new ScreenRect(0, 0, 1000, 800), true, "window"), second with { Id = 1, Locator = "Hyperlink:Issue #42", Occurrence = 1 }],
            second);

        now.ShouldNotBeNull().Id.ShouldBe(1);
    }

    private static readonly UiElement Frame = new(0, "Window", "Dialog", new ScreenRect(0, 0, 1000, 800), true, "window");

    [Fact]
    public void A_vision_element_renamed_by_the_model_is_found_by_its_box()
    {
        var before = new UiElement(1, "Button", "OK", new ScreenRect(100, 100, 60, 20), true, "vision:1", Source: ElementSource.Vision);
        var now = new UiElement(1, "Button", "Ok button", new ScreenRect(103, 97, 60, 20), true, "vision:1", Source: ElementSource.Vision);

        ElementFinder.Same([Frame, now], before).ShouldBe(now);
    }

    [Fact]
    public void A_read_text_line_is_not_matched_by_place_when_its_text_changed()
    {
        var before = new UiElement(1, VisionRoles.ReadText, "Saved", new ScreenRect(100, 100, 60, 20), true, "ReadText:Saved", Source: ElementSource.Vision);
        var other = before with { Name = "Failed", Locator = "ReadText:Failed" };

        ElementFinder.Same([Frame, other], before).ShouldBeNull();
    }

    [Fact]
    public void A_drawn_box_is_not_matched_to_a_text_line_under_it()
    {
        var box = new UiElement(1, "Button", "OK", new ScreenRect(100, 100, 60, 20), true, "vision:1", Source: ElementSource.Vision);
        var line = new UiElement(1, VisionRoles.ReadText, "Done", box.Bounds, true, "ReadText:Done", Source: ElementSource.Vision);

        ElementFinder.Same([Frame, line], box).ShouldBeNull();
    }

    [Fact]
    public void A_text_line_is_not_matched_by_box_alone()
    {
        var before = new UiElement(1, TextLines.Role, "Saved", new ScreenRect(100, 100, 60, 20), true, "Text:Saved", Source: ElementSource.Vision);
        var other = before with { Name = "Failed", Locator = "Text:Failed" };

        ElementFinder.Same([Frame, other], before).ShouldBeNull();
    }

    [Fact]
    public void A_vision_element_is_not_swapped_for_a_text_line_in_its_place()
    {
        var before = new UiElement(1, "Button", "OK", new ScreenRect(100, 100, 60, 20), true, "vision:1", Source: ElementSource.Vision);
        var text = new UiElement(1, TextLines.Role, "Done", before.Bounds, true, "Text:Done", Source: ElementSource.Vision);

        ElementFinder.Same([Frame, text], before).ShouldBeNull();
    }

    [Fact]
    public void A_ui_tree_element_is_not_matched_by_box_alone()
    {
        var before = new UiElement(1, "Button", "OK", new ScreenRect(100, 100, 60, 20), true, "Button:OK");
        var renamed = new UiElement(1, "Button", "Ok button", new ScreenRect(100, 100, 60, 20), true, "Button:Ok button");

        ElementFinder.Same([Frame, renamed], before).ShouldBeNull();
    }

    [Fact]
    public void A_vision_box_that_moved_away_is_gone()
    {
        var before = new UiElement(1, "Button", "OK", new ScreenRect(100, 100, 60, 20), true, "vision:1", Source: ElementSource.Vision);
        var far = new UiElement(1, "Button", "Ok button", new ScreenRect(400, 400, 60, 20), true, "vision:1", Source: ElementSource.Vision);

        ElementFinder.Same([Frame, far], before).ShouldBeNull();
    }

    // Asked again, the model names and kinds a box it drew in other words: on the same place it is the same thing, a smaller thing off its centre or a neighbour is not.
    [Theory]
    [InlineData("Image", "Trash can", 302, 121, 36, 18, true)]
    [InlineData(VisionRoles.ReadText, "Delete", 308, 123, 24, 14, true)]
    [InlineData("Button", "Close", 302, 122, 8, 8, false)]
    [InlineData("Button", "Close", 345, 120, 40, 20, false)]
    [InlineData("Image", "Trash can", 305, 120, 40, 20, true)]
    [InlineData("Image", "Trash can", 320, 120, 40, 20, false)] // both centres inside, but the click lands on x = 340: outside the half-open box
    [InlineData("Image", "Trash can", 300, 140, 40, 20, false)]
    public void A_box_drawn_on_the_same_place_is_the_same_thing(string role, string name, int x, int y, int width, int height, bool same)
    {
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 40, 20), true, "vision:Button:Delete", Source: ElementSource.Vision);

        ElementFinder.SameThing(bin, new UiElement(4, role, name, new ScreenRect(x, y, width, height), true, $"vision:{role}:{name}", Source: ElementSource.Vision)).ShouldBe(same);
    }

    // A line VERA read is found again by its text, and the system's own elements by what they are: the place alone never makes them the same.
    [Fact]
    public void Only_a_drawn_box_is_the_same_thing_by_its_place()
    {
        var line = new UiElement(1, VisionRoles.ReadText, "Delete", new ScreenRect(300, 120, 40, 20), true, "vision:ReadText:Delete", Source: ElementSource.Vision);
        var listed = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 40, 20), true, "Button:Delete");
        var other = new UiElement(2, "Button", "Remove", new ScreenRect(300, 120, 40, 20), true, "vision:Button:Remove", Source: ElementSource.Vision);

        ElementFinder.SameThing(line, other).ShouldBeFalse();
        ElementFinder.SameThing(listed, other with { Source = ElementSource.UiTree }).ShouldBeFalse();
        ElementFinder.SameThing(listed, listed with { Id = 3, Name = "delete " }).ShouldBeTrue();
    }

    // Matched by place only, the box is acted on as approved, unless the model now reads it as something else that is risky:
    // the tester approved "Send", not "Delete account". The same name in other case is not another name.
    [Theory]
    [InlineData("Button", "Delete account", true)]
    [InlineData("Button", "Pay now", true)]
    [InlineData("Image", "Paper plane", false)]
    [InlineData("Image", "send ", false)]
    public void A_box_read_again_as_another_risky_thing_is_not_what_was_approved(string role, string name, bool renamed)
    {
        var send = new UiElement(1, "Button", "Send", new ScreenRect(300, 120, 40, 20), true, "vision:Button:Send", Source: ElementSource.Vision);
        var again = send with { Id = 4, Role = role, Name = name };

        ElementFinder.RenamedToRisky(send, again, RiskRules.Default).ShouldBe(renamed);
    }

    // What VERA did, in the tester's words: by place only, both what was approved and what the model reads there now.
    [Fact]
    public void An_element_matched_by_place_only_is_described_by_both_names()
    {
        var send = new UiElement(1, "Button", "Send", new ScreenRect(300, 120, 40, 20), true, "vision:Button:Send", Source: ElementSource.Vision);

        ElementFinder.DescribeActed(send, send with { Id = 4, Role = "Image", Name = "Paper plane" }).ShouldBe("button \"Send\" (read again as image \"Paper plane\")");
        ElementFinder.DescribeActed(send, send with { Id = 4, Name = "send" }).ShouldBe("button \"send\"");
        ElementFinder.Renamed(send, send with { Name = "Delete account" }).ShouldBe("button \"Send\" is now read as button \"Delete account\", so VERA did nothing.");
    }
}
