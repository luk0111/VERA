using Vera.Core;

namespace Vera.Application.Tests;

public sealed class ElementFinderDescribeTests
{
    [Theory]
    [InlineData("", "Save", "\"Save\"")]
    [InlineData("IconNear", "Search", "the icon near \"Search\"")]
    [InlineData("FieldNear", "Email", "the field near \"Email\"")]
    [InlineData("TextUnder", "File", "the text area under \"File\"")]
    [InlineData("Button", "Save", "button \"Save\"")]
    public void Recorded_things_are_written_in_the_testers_words(string role, string name, string expected)
    {
        ElementFinder.Describe(new UiElement(0, role, name, new ScreenRect(0, 0, 0, 0), IsEnabled: true, Locator: "")).ShouldBe(expected);
    }

    // A saved recording must load. Quotes around the whole name go away then, but it means the same thing.
    public static TheoryData<string, StepCommand> SavedSteps => new()
    {
        { "click \"Save\"", new ClickStep("Save") },
        { "click the icon near \"Search\"", new ClickStep("the icon near \"Search\"") },
        { "type \"john@test.com\" into the field near \"Email\"", new TypeStep("john@test.com", "the field near \"Email\"") },
        { "type \"hello\" into the text area under \"File\"", new TypeStep("hello", "the text area under \"File\"") },
        { "type \"{{secret:name}}\" into the field near \"Password\"", new TypeStep("{{secret:name}}", "the field near \"Password\"") },
    };

    [Theory]
    [MemberData(nameof(SavedSteps))]
    public void Recorded_steps_load_again(string line, StepCommand expected)
    {
        StepParser.Parse(line).ShouldBe(expected);
    }
}
