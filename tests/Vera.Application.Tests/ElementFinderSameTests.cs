using Vera.Core;

namespace Vera.Application.Tests;

public sealed class ElementFinderSameTests
{
    [Fact]
    public void The_second_of_two_OK_buttons_is_still_found_when_the_first_is_gone()
    {
        var second = new UiElement(2, "Button", "OK", new ScreenRect(100, 300, 60, 20), true, "Button:OK#2");

        // In the new reading the first OK is gone, so this one is numbered and counted first.
        var now = ElementFinder.Same([new UiElement(0, "Window", "Dialog", new ScreenRect(0, 0, 1000, 800), true, "window"), second with { Id = 1, Locator = "Button:OK" }], second);

        now.ShouldNotBeNull().Id.ShouldBe(1);
    }

    [Fact]
    public void Of_two_OK_buttons_the_nearest_to_where_it_was_is_the_same_one()
    {
        var second = new UiElement(2, "Button", "OK", new ScreenRect(100, 300, 60, 20), true, "Button:OK#2");
        UiElement[] now =
        [
            new(0, "Window", "Dialog", new ScreenRect(0, 0, 1000, 800), true, "window"),
            new(1, "Button", "OK", new ScreenRect(100, 110, 60, 20), true, "Button:OK"),
            new(2, "Button", "OK", new ScreenRect(100, 310, 60, 20), true, "Button:OK#2"),
        ];

        ElementFinder.Same(now, second).ShouldNotBeNull().Id.ShouldBe(2);
    }
}
