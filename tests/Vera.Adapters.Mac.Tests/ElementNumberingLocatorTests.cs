using Vera.Adapters.Desktop;
using Vera.Core;

namespace Vera.Adapters.Mac.Tests;

/// <summary>Numbering is shared with Windows; this runs on macOS too.</summary>
public sealed class ElementNumberingLocatorTests
{
    private static readonly ScreenRect Window = new(0, 0, 1000, 800);

    [Fact]
    public void Two_elements_with_the_same_locator_are_told_apart()
    {
        var elements = ElementNumbering.Number("Dialog", Window, [Raw("Button", "OK", 100, 100), Raw("Button", "OK", 100, 300), Raw("Button", "Cancel", 300, 300)]);

        elements.Skip(1).Select(e => e.Locator).ShouldBe(["Button:OK", "Button:OK#2", "Button:Cancel"]);
    }

    [Fact]
    public void Automation_ids_that_repeat_are_told_apart_too()
    {
        var elements = ElementNumbering.Number("List", Window, [Raw("Button", "Delete", 100, 100) with { AutomationId = "delete" }, Raw("Button", "Delete", 100, 300) with { AutomationId = "delete" }]);

        elements.Skip(1).Select(e => e.Locator).ShouldBe(["delete", "delete#2"]);
    }

    [Theory]
    [InlineData("Button:OK#2", "Button:OK")]
    [InlineData("Button:OK", "Button:OK")]
    [InlineData("Button:Row #3 of 5", "Button:Row #3 of 5")]
    public void A_locator_without_its_count_is_what_follows_an_element_into_a_new_reading(string locator, string withoutCount) =>
        Locators.WithoutCount(locator).ShouldBe(withoutCount);

    private static RawElement Raw(string role, string name, int x, int y) =>
        new(role, name, new ScreenRect(x, y, 60, 20), IsEnabled: true, IsOffscreen: false, AutomationId: "", Value: null);
}
