using Microsoft.Extensions.AI;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>What the tester chose to send, by window; anything not answered for is covered.</summary>
public sealed class PrivacyChoiceTests
{
    private static readonly HashSet<PrivateKind> Email = [PrivateKind.Email];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_window_not_answered_for_sends_nothing() => new PrivacyChoice().SendFor("Inbox - Gmail").ShouldBeEmpty();

    [Fact]
    public void A_window_answered_for_sends_what_the_tester_chose()
    {
        var choice = new PrivacyChoice();
        choice.Remember("Inbox - Gmail", Email);

        choice.SendFor("Inbox - Gmail").ShouldBe(Email);
        choice.SendFor("Speed Dial").ShouldBeEmpty();
    }

    // The chat's own text has no window: it is about the window read last.
    [Fact]
    public void Without_a_window_the_last_answer_holds()
    {
        var choice = new PrivacyChoice();
        choice.Remember("Speed Dial", new HashSet<PrivateKind>());
        choice.Remember("Inbox - Gmail", Email);

        choice.SendFor(null).ShouldBe(Email);
    }

    [Fact]
    public async Task The_model_gets_an_email_the_tester_chose_to_send_on_the_picture_and_in_the_text()
    {
        var window = new UiElement(0, "Window", "Inbox", new ScreenRect(0, 0, 400, 300), true, "w");
        var line = new UiElement(1, TextLines.Role, "Write to ana@example.com", new ScreenRect(10, 50, 200, 20), true, "Text:x", "Write to ana@example.com", ElementSource.Vision);
        var screen = new ScreenState("Inbox", [window, line], SetOfMarksTests.WhitePng(400, 300), []);
        var choice = new PrivacyChoice();
        choice.Remember("Inbox", Email);
        var chat = new RecordingChatClient("""{"action":"click","target":1,"reason":"r"}""");
        var client = new ChatLlmClient(new PersonalDataChatClient(chat, [], choice), hideWords: [], choice: choice);

        await client.DecideNextActionAsync(new TestTask("Find", "x", new AppTarget("Inbox", AppPlatform.Desktop, "")), screen, [], Ct);

        chat.Calls[0].Messages[^1].Text.ShouldContain("ana@example.com");
        chat.Calls[0].Messages[^1].Contents.OfType<DataContent>().Single().Data.ToArray()
            .ShouldBe(ModelImage.Build(screen, Vision.ImagePipeline.Default).SentPng);
    }

    [Fact]
    public async Task The_model_gets_the_email_covered_on_a_window_not_answered_for()
    {
        var window = new UiElement(0, "Window", "Inbox", new ScreenRect(0, 0, 400, 300), true, "w");
        var line = new UiElement(1, TextLines.Role, "Write to ana@example.com", new ScreenRect(10, 50, 200, 20), true, "Text:x", "Write to ana@example.com", ElementSource.Vision);
        var screen = new ScreenState("Inbox", [window, line], SetOfMarksTests.WhitePng(400, 300), []);
        var choice = new PrivacyChoice();
        choice.Remember("Speed Dial", Email);
        var chat = new RecordingChatClient("""{"action":"click","target":1,"reason":"r"}""");
        var client = new ChatLlmClient(new PersonalDataChatClient(chat, [], choice), hideWords: [], choice: choice);

        await client.DecideNextActionAsync(new TestTask("Find", "x", new AppTarget("Inbox", AppPlatform.Desktop, "")), screen, [], Ct);

        chat.Calls[0].Messages[^1].Text.ShouldNotContain("ana@example.com");
    }
}
