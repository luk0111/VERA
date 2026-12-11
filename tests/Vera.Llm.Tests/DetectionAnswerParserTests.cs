using Shouldly;

using Vera.Core;
using Vera.Llm.Detection;

namespace Vera.Llm.Tests;

public sealed class DetectionAnswerParserTests
{
    [Fact]
    public void A_gemini_box_is_read_y_first()
    {
        var list = DetectionAnswerParser.Parse("""[{"role":"Button","label":"OK","box_2d":[500,250,550,300]}]""", 1000, 800, 10);

        list.ShouldNotBeNull().Single().Bounds.ShouldBe(new ScreenRect(250, 400, 50, 40));
    }

    [Fact]
    public void A_qwen_box_is_read_x_first()
    {
        var list = DetectionAnswerParser.Parse("""{"elements":[{"role":"Edit","label":"Search","bbox_2d":[100,50,400,100]}]}""", 1000, 800, 10);

        list.ShouldNotBeNull().Single().Bounds.ShouldBe(new ScreenRect(100, 40, 300, 40));
    }

    [Fact]
    public void A_fenced_answer_is_read()
    {
        var list = DetectionAnswerParser.Parse("```json\n[{\"role\":\"Button\",\"name\":\"OK\",\"box_2d\":[0,0,500,500]}]\n```", 100, 100, 10);

        list.ShouldNotBeNull().Single().Name.ShouldBe("OK");
    }

    [Fact]
    public void Prose_gives_null() =>
        DetectionAnswerParser.Parse("I cannot see any elements.", 100, 100, 10).ShouldBeNull();

    [Fact]
    public void Inverted_and_out_of_range_boxes_are_dropped()
    {
        var answer = """[{"role":"Button","label":"a","box_2d":[500,500,100,100]},{"role":"Button","label":"b","box_2d":[0,0,1200,500]},{"role":"Button","label":"c","box_2d":[0,0,1,1]}]""";

        DetectionAnswerParser.Parse(answer, 100, 100, 10).ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    public void An_unknown_role_becomes_Button()
    {
        var list = DetectionAnswerParser.Parse("""[{"role":"Gizmo","label":"x","box_2d":[0,0,500,500]}]""", 100, 100, 10);

        list.ShouldNotBeNull().Single().Role.ShouldBe("Button");
    }

    [Fact]
    public void Only_max_elements_are_kept()
    {
        var items = string.Join(",", Enumerable.Range(0, 5).Select(i => $$"""{"role":"Button","label":"b{{i}}","box_2d":[0,0,500,500]}"""));

        DetectionAnswerParser.Parse($"[{items}]", 100, 100, 3).ShouldNotBeNull().Count.ShouldBe(3);
    }
}
