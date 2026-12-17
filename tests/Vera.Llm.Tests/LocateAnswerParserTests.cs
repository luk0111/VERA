using Shouldly;

using Vera.Core;
using Vera.Llm.Detection;
using Vera.Vision.Detection;

namespace Vera.Llm.Tests;

public sealed class LocateAnswerParserTests
{
    private static readonly int[] Marked = [1, 2, 3];

    [Fact]
    public void A_pick_of_a_marked_number()
    {
        var answer = LocateAnswerParser.Parse("""{"pick": 2, "reason": "It says Save"}""", BoxFormat.YxGemini, 1000, 500, Marked);

        answer.ShouldBe(new Picked(2, "It says Save"));
    }

    [Fact]
    public void A_pick_of_an_unmarked_number_is_unreadable()
    {
        LocateAnswerParser.Parse("""{"pick": 7}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();
        LocateAnswerParser.Parse("""{"pick": 0}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();
    }

    [Fact]
    public void A_gemini_box_is_turned_into_pixels()
    {
        var answer = LocateAnswerParser.Parse("""{"box_2d":[100,200,300,400],"role":"Button","label":"OK"}""", BoxFormat.YxGemini, 1000, 500, Marked);

        var boxed = answer.ShouldBeOfType<Boxed>();
        boxed.Element.ShouldBe(new DetectedElement("Button", "OK", new ScreenRect(200, 50, 200, 100)));
    }

    [Fact]
    public void A_qwen_box_uses_x_first()
    {
        var answer = LocateAnswerParser.Parse("""{"bbox_2d":[100,200,300,400],"role":"Edit","label":"Name"}""", BoxFormat.XyQwen, 1000, 500, Marked);

        answer.ShouldBeOfType<Boxed>().Element.Bounds.ShouldBe(new ScreenRect(100, 100, 200, 100));
    }

    [Theory]
    [InlineData("""{"box_2d":[100,200,1300,400]}""")]
    [InlineData("""{"box_2d":[-80,200,300,400]}""")]
    [InlineData("""{"box_2d":[100,200,100,400]}""")]
    [InlineData("""{"box_2d":[300,200,100,400]}""")]
    [InlineData("""{"box_2d":[100,200,300]}""")]
    [InlineData("""{"box_2d":"here"}""")]
    public void A_box_outside_0_to_1000_or_empty_is_unreadable(string json) =>
        LocateAnswerParser.Parse(json, BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();

    [Fact]
    public void Found_false_is_not_there()
    {
        var answer = LocateAnswerParser.Parse("""{"found": false, "reason": "No Save button"}""", BoxFormat.YxGemini, 1000, 500, Marked);

        answer.ShouldBe(new NotThere("No Save button"));
    }

    [Fact]
    public void Gave_up_keeps_the_reason()
    {
        var answer = LocateAnswerParser.Parse("""{"gave_up": true, "reason": "The window is blank"}""", BoxFormat.YxGemini, 1000, 500, Marked);

        answer.ShouldBe(new GaveUp("The window is blank"));
    }

    [Fact]
    public void Prose_around_the_json_is_ignored()
    {
        var answer = LocateAnswerParser.Parse("Sure! ```json\n{\"pick\": 3}\n``` Hope that helps.", BoxFormat.YxGemini, 1000, 500, Marked);

        answer.ShouldBeOfType<Picked>().Number.ShouldBe(3);
    }

    [Theory]
    [InlineData("I can't see it.")]
    [InlineData("""{"answer": "the Save button"}""")]
    public void Anything_else_is_unreadable(string text) =>
        LocateAnswerParser.Parse(text, BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();
}
