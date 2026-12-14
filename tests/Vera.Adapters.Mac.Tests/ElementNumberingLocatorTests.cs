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

    [Fact]
    public void A_number_in_the_name_is_kept_and_only_the_count_is_added()
    {
        var elements = ElementNumbering.Number("Issues", Window, [Raw("Hyperlink", "Issue #42", 100, 100), Raw("Hyperlink", "Issue #42", 100, 300)]);

        elements.Skip(1).Select(e => e.Locator).ShouldBe(["Hyperlink:Issue #42", "Hyperlink:Issue #42#2"]);
        elements.Skip(1).Select(e => e.Occurrence).ShouldBe([1, 2]);
    }

    // Only the count VERA added is taken off, never a number that is part of the name or AutomationId.
    [Theory]
    [InlineData("Button:OK#2", 2, "Button:OK")]
    [InlineData("Button:OK", 1, "Button:OK")]
    [InlineData("Button:Row #3 of 5", 1, "Button:Row #3 of 5")]
    [InlineData("Hyperlink:Issue #42", 1, "Hyperlink:Issue #42")]
    [InlineData("Hyperlink:Issue #42#2", 2, "Hyperlink:Issue #42")]
    [InlineData("row#1", 1, "row#1")]
    public void A_locator_without_its_count_is_what_follows_an_element_into_a_new_reading(string locator, int occurrence, string withoutCount) =>
        Locators.WithoutCount(new UiElement(1, "Button", "x", new ScreenRect(0, 0, 1, 1), true, locator, Occurrence: occurrence)).ShouldBe(withoutCount);

    private static RawElement Raw(string role, string name, int x, int y) =>
        new(role, name, new ScreenRect(x, y, 60, 20), IsEnabled: true, IsOffscreen: false, AutomationId: "", Value: null);
}
