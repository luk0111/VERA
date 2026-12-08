using Vera.Core;

namespace Vera.Llm.Tests;

public sealed class AgentAnswerParserTests
{
    private static readonly UiElement[] Elements =
    [
        new(0, "Window", "App", new ScreenRect(100, 50, 800, 600), true, "window"),
        new(7, "Button", "Log in", new ScreenRect(10, 10, 80, 30), true, "login"),
    ];

    [Fact]
    public void A_plain_click_is_read()
    {
        var action = AgentAnswerParser.Parse("""{"action":"click","target":7,"text":null,"reason":"It says Log in"}""", Elements);

        action.ShouldBe(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));
    }

    [Fact]
    public void Json_inside_text_and_fences_is_read()
    {
        var action = AgentAnswerParser.Parse("Sure:\n```json\n{\"action\":\"Click\",\"target\":7,\"reason\":\"r\"}\n```", Elements);

        action.ShouldNotBeNull().Type.ShouldBe(AgentActionType.Click);
        action.Target.ShouldBe(ActionTarget.Element(7));
    }

    [Fact]
    public void Fail_needs_no_target()
    {
        var action = AgentAnswerParser.Parse("""{"action":"fail","target":null,"reason":"Not there"}""", Elements);

        action.ShouldBe(new AgentAction(AgentActionType.Fail, null, null, "Not there"));
    }

    [Fact]
    public void Press_key_is_read()
    {
        var action = AgentAnswerParser.Parse("""{"action":"press_key","target":null,"text":"Enter","reason":"r"}""", Elements);

        action.ShouldBe(new AgentAction(AgentActionType.PressKey, null, "Enter", "r"));
    }

    [Fact]
    public void A_missing_reason_is_empty()
    {
        AgentAnswerParser.Parse("""{"action":"fail"}""", Elements).ShouldNotBeNull().Reason.ShouldBe("");
    }

    [Fact]
    public void An_unknown_target_is_rejected()
    {
        AgentAnswerParser.Parse("""{"action":"click","target":99,"reason":"r"}""", Elements).ShouldBeNull();
    }

    [Fact]
    public void The_window_cannot_be_the_target()
    {
        AgentAnswerParser.Parse("""{"action":"click","target":0,"reason":"r"}""", Elements).ShouldBeNull();
    }

    [Theory]
    [InlineData("double_click", AgentActionType.DoubleClick)]
    [InlineData("right_click", AgentActionType.RightClick)]
    [InlineData("hover", AgentActionType.Hover)]
    public void Every_kind_of_pointing_is_read(string name, AgentActionType type)
    {
        var action = AgentAnswerParser.Parse($$"""{"action":"{{name}}","target":7,"reason":"r"}""", Elements);

        action.ShouldBe(new AgentAction(type, ActionTarget.Element(7), null, "r"));
    }

    [Fact]
    public void A_point_on_the_image_becomes_a_point_on_the_screen()
    {
        // The model saw the window shrunk to half; the window starts at (100, 50).
        var action = AgentAnswerParser.Parse("""{"action":"click","target":{"x":20,"y":10},"reason":"r"}""", Elements, imageScale: 0.5);

        action.ShouldNotBeNull().Target.ShouldBe(ActionTarget.At(new ScreenPoint(140, 70)));
    }

    [Fact]
    public void A_point_outside_the_window_is_rejected()
    {
        AgentAnswerParser.Parse("""{"action":"click","target":{"x":900,"y":10},"reason":"r"}""", Elements).ShouldBeNull();
    }

    [Fact]
    public void A_drag_needs_where_to_drop()
    {
        AgentAnswerParser.Parse("""{"action":"drag","target":7,"reason":"r"}""", Elements).ShouldBeNull();
        AgentAnswerParser.Parse("""{"action":"drag","target":7,"to":{"x":5,"y":5},"reason":"r"}""", Elements)
            .ShouldBe(new AgentAction(AgentActionType.Drag, ActionTarget.Element(7), null, "r", ActionTarget.At(new ScreenPoint(105, 55))));
    }

    [Fact]
    public void A_scroll_without_a_target_scrolls_the_window()
    {
        AgentAnswerParser.Parse("""{"action":"scroll","delta_y":3,"reason":"r"}""", Elements)
            .ShouldBe(new AgentAction(AgentActionType.Scroll, ActionTarget.Element(0), null, "r", DeltaY: 3));
    }

    [Fact]
    public void A_scroll_that_moves_nowhere_is_rejected()
    {
        AgentAnswerParser.Parse("""{"action":"scroll","target":7,"reason":"r"}""", Elements).ShouldBeNull();
    }

    [Fact]
    public void Giving_up_needs_no_target()
    {
        AgentAnswerParser.Parse("""{"action":"give_up","reason":"The page never loads"}""", Elements)
            .ShouldBe(new AgentAction(AgentActionType.GiveUp, null, null, "The page never loads"));
    }

    [Fact]
    public void Garbage_is_rejected()
    {
        AgentAnswerParser.Parse("I think it's the blue one", Elements).ShouldBeNull();
    }
}
