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
}
