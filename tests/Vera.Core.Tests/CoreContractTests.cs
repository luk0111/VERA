using Vera.Core;

namespace Vera.Core.Tests;

public sealed class CoreContractTests
{
    private static readonly ScreenRect Window = new(0, 0, 400, 300);

    [Fact]
    public void A_target_is_a_numbered_element_or_a_point()
    {
        ActionTarget.Element(5).ShouldBe(new ElementTarget(5));
        ActionTarget.At(new ScreenPoint(30, 40)).ShouldBe(new PointTarget(new ScreenPoint(30, 40)));
    }

    [Fact]
    public void An_element_number_is_never_negative()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ActionTarget.Element(-1));
    }

    [Fact]
    public void Everything_made_today_keeps_its_meaning()
    {
        var element = new UiElement(1, "Button", "OK", Window, true, "ok");
        var screen = new ScreenState("App", [element], ReadOnlyMemory<byte>.Empty, []);
        var target = new AppTarget("App", AppPlatform.Desktop, "");

        element.Source.ShouldBe(ElementSource.UiTree);
        screen.Texts.ShouldBeEmpty();
        target.Mode.ShouldBe(InteractionMode.UiTree);
        target.ResetCommand.ShouldBeNull();
    }

    [Fact]
    public void A_step_and_a_run_can_keep_what_VERA_saw_for_reports()
    {
        var screen = new ScreenState("App", [], ReadOnlyMemory<byte>.Empty, []);
        var action = new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "It says OK");
        var evidence = new Evidence(EvidenceKind.TextShown, "Saved");

        new AgentStep(1, screen, action, TimeSpan.Zero).Note.ShouldBeNull();
        new AgentStep(1, screen, action, TimeSpan.Zero, Note: "button \"OK\" (element 1)").Note.ShouldBe("button \"OK\" (element 1)");
        new AgentRunResult(new TestTask("t", "e", new AppTarget("App", AppPlatform.Desktop, "")), Verdict.Passed, "r", []).Evidence.ShouldBeEmpty();
        new AgentRunResult(new TestTask("t", "e", new AppTarget("App", AppPlatform.Desktop, "")), Verdict.Passed, "r", [], [evidence]).Evidence.ShouldBe([evidence]);
    }

    [Fact]
    public void Texts_read_off_the_screen_keep_their_boxes()
    {
        var text = new ScreenText("Wrong password", new ScreenRect(10, 20, 120, 16), 0.9);

        new ScreenState("App", [], ReadOnlyMemory<byte>.Empty, [], [text]).Texts.ShouldBe([text]);
    }

    [Fact]
    public void A_failed_action_says_why()
    {
        new ActionFailedException("Element 9 is not on the latest screen.").Message.ShouldBe("Element 9 is not on the latest screen.");
    }

    [Fact]
    public void The_same_screen_has_the_same_fingerprint_even_if_the_picture_differs()
    {
        // A blinking cursor changes the picture, not what is on the screen.
        ScreenFingerprint.Of(Screen(png: [1])).Matches(ScreenFingerprint.Of(Screen(png: [2]))).ShouldBeTrue();
    }

    [Theory]
    [InlineData("title")]
    [InlineData("moved")]
    [InlineData("value")]
    [InlineData("text")]
    public void A_change_on_the_screen_changes_the_fingerprint(string change)
    {
        var changed = change switch
        {
            "title" => Screen(title: "Other"),
            "moved" => Screen(y: 50),
            "value" => Screen(value: "cats"),
            _ => Screen(text: "Saved"),
        };

        ScreenFingerprint.Of(Screen()).Matches(ScreenFingerprint.Of(changed)).ShouldBeFalse();
    }

    private static ScreenState Screen(string title = "App", int y = 20, string value = "", string text = "Ready", byte[]? png = null) =>
        new(title, [new UiElement(0, "Window", title, Window, true, "window"), new UiElement(1, "Edit", "Search", new ScreenRect(10, y, 100, 20), true, "q", value)],
            png ?? [], [], [new ScreenText(text, new ScreenRect(10, 200, 60, 16), 1)]);
}
