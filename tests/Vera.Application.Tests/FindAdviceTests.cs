using Vera.Knowledge;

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
    public void A_doubt_is_passed_on() =>
        FindAdvice.For(StepUse.Click, "the Save button", Knowledge, AppKind.Unknown, "it is too big to be a button").Split('\n')[^1]
            .ShouldBe("Your last answer didn't fit: it is too big to be a button. Look again, and answer the same only if you are sure.");

    private static string[] Lines(StepUse use, string description) => FindAdvice.For(use, description, Knowledge, AppKind.Unknown).Split('\n');
}
