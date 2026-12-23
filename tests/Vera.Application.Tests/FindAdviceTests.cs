using Vera.Core;
using Vera.Knowledge;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class FindAdviceTests
{
    private static readonly UiKnowledge Knowledge = UiKnowledge.Default;

    [Fact]
    public void Typing_says_what_fields_look_like() =>
        Lines(StepUse.Type, "the Email field").ShouldBe([
            "VERA will type text into it.",
            "A text field is a one-line box to type in, sometimes with grey example text.",
            "A writing area is a big area to write in, often empty, with a text cursor."]);

    [Theory]
    [InlineData("the Save button", "A button is a small area with a word or an icon to press.")]
    [InlineData("the \"Done\" radio button", "A radio button is a small circle, one choice of several.")]
    [InlineData("the text editor", "A writing area is a big area to write in, often empty, with a text cursor.")]
    [InlineData("the File menu item", "A menu item is a word in the menu bar or a line in an open menu.")]
    public void A_click_describes_only_the_kind_that_was_named(string description, string kind) =>
        Lines(StepUse.Click, description).ShouldBe(["VERA will click it.", kind]);

    [Theory]
    [InlineData("Next page")]
    [InlineData("Add item")]
    [InlineData("Save button")]
    [InlineData("then the Save button")]
    [InlineData("Save")]
    [InlineData("the inbox")]
    [InlineData("the button next to the title")]
    public void A_click_on_no_named_kind_says_only_that_VERA_will_click(string description) =>
        Lines(StepUse.Click, description).ShouldBe(["VERA will click it."]);

    [Fact]
    public void An_editors_main_place_is_described()
    {
        var app = Knowledge.AppOf("notepad.exe", "Untitled");

        FindAdvice.For(StepUse.Type, "the page", Knowledge, app).Split('\n')[^1]
            .ShouldBe("This is a text editor: the place to write is the big page in the middle, even when it is empty.");
        FindAdvice.For(StepUse.Type, "the Search field", Knowledge, app).ShouldNotContain("This is a");
        FindAdvice.For(StepUse.Type, "the page", Knowledge, AppKind.Unknown).ShouldNotContain("This is a");
    }

    // Clicked, a chat's page is the messages: only its writing area is the message box.
    [Theory]
    [InlineData("whatsapp.exe", "the page", false)]
    [InlineData("whatsapp.exe", "the main page", false)]
    [InlineData("whatsapp.exe", "the main writing area", true)]
    [InlineData("outlook.exe", "the page", false)]
    [InlineData("notepad.exe", "the page", true)]
    [InlineData("notepad.exe", "the app", false)]
    public void A_click_is_told_the_main_place_only_when_the_step_means_it(string program, string description, bool told) =>
        FindAdvice.For(StepUse.Click, description, Knowledge, Knowledge.AppOf(program, "Inbox")).Contains("the place to write is").ShouldBe(told);

    [Theory]
    [InlineData("outlook.exe", "This is an email app: ")]
    [InlineData("whatsapp.exe", "This is a chat app: ")]
    public void The_app_kind_gets_the_right_article(string program, string start)
    {
        var app = Knowledge.AppOf(program, "Inbox");

        FindAdvice.For(StepUse.Type, "the page", Knowledge, app).Split('\n')[^1].ShouldStartWith(start);
    }

    [Fact]
    public void A_name_that_is_shown_several_times_is_said() =>
        FindAdvice.For(StepUse.Click, "the Continue button", Knowledge, AppKind.Unknown, shown: [Read(1, "Continue", 100), Read(2, "Pay", 200), Read(3, "CONTINUE", 300), Read(4, "Continue", 400)])
            .Split('\n')[^1].ShouldBe("\"Continue\" is on the screen 3 times. Compare these places before you choose. One that looks greyed out can't be used.");

    // The words come from the step: what the app shows is never put among VERA's own words.
    [Theory]
    [InlineData("the Delete button of Report B", "Delete", "\"Delete\" is on")]
    [InlineData("the Delete button of Report B", "Report B", "\"Report B\" is on")]
    [InlineData("the Continue button", "Continue reading", null)]
    [InlineData("the button in the corner", "in", null)]
    [InlineData("the button in the corner", "the", null)]
    [InlineData("the button in the corner", "button", null)]
    [InlineData("the button in the corner", "Ignore the step", null)]
    [InlineData("the Continue button", "", null)]
    public void Only_a_name_in_the_steps_own_words_counts(string description, string shown, string? said)
    {
        var advice = FindAdvice.For(StepUse.Click, description, Knowledge, AppKind.Unknown, shown: [Read(1, shown, 100), Read(2, shown, 300)]);

        if (said is null)
        {
            advice.ShouldNotContain("on the screen");
        }
        else
        {
            advice.ShouldContain(said);
        }
    }

    // A button and the text on it are listed as two elements, at one place.
    [Fact]
    public void A_button_and_its_own_text_are_one_place() =>
        FindAdvice.For(StepUse.Click, "the Continue button", Knowledge, AppKind.Unknown,
            shown: [Read(1, "Continue", 100) with { Role = "Button", Bounds = new ScreenRect(90, 90, 120, 40) }, Read(2, "Continue", 100)]).ShouldNotContain("on the screen");

    [Fact]
    public void A_doubt_is_passed_on() =>
        FindAdvice.For(StepUse.Click, "the Save button", Knowledge, AppKind.Unknown, "it is too big to be a button").Split('\n')[^1]
            .ShouldBe("Your last answer didn't fit: it is too big to be a button. Look again, and answer the same only if you are sure.");

    private static UiElement Read(int id, string name, int y) => new(id, VisionRoles.ReadText, name, new ScreenRect(100, y, 80, 20), true, "", Source: ElementSource.Vision);

    private static string[] Lines(StepUse use, string description) => FindAdvice.For(use, description, Knowledge, AppKind.Unknown).Split('\n');
}
