using Shouldly;

using Vera.Core;

using Xunit;

namespace Vera.Application.Tests;

public class TextInsideTests
{
    private static readonly UiElement Window = new(0, "Window", "Notes", new ScreenRect(0, 0, 400, 300), true, "window");
    private static readonly UiElement Area = new(1, "Document", "Document", new ScreenRect(0, 40, 400, 260), true, "Document:Document", null, ElementSource.Vision);

    [Fact]
    public void Lines_inside_the_area_are_its_text()
    {
        var screen = Screen(Line("File", 10), Line("world", 90), Line("hello", 60));

        TextInside.Of(Area, screen).ShouldBe("hello\nworld");
    }

    [Fact]
    public void Text_read_elsewhere_makes_an_empty_area_empty() => TextInside.Of(Area, Screen(Line("File", 10))).ShouldBe("");

    [Fact]
    public void Nothing_read_at_all_is_unknown() => TextInside.Of(Area, Screen()).ShouldBeNull();

    [Fact]
    public void The_systems_own_value_counts_first() => TextInside.Of(Area with { Value = "cats" }, Screen(Line("dogs", 60))).ShouldBe("cats");

    [Fact]
    public void An_element_the_system_listed_without_a_value_is_unknown() =>
        TextInside.Of(Area with { Source = ElementSource.UiTree }, Screen(Line("hello", 60))).ShouldBeNull();

    private static ScreenText Line(string text, int y) => new(text, new ScreenRect(10, y, 60, 16), 0.9);

    private static ScreenState Screen(params ScreenText[] texts) => new("Notes", [Window, Area], ReadOnlyMemory<byte>.Empty, [], texts);
}
