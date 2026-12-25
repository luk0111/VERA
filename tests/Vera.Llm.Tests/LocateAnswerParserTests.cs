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

    [Fact]
    public void A_null_pick_next_to_a_box_is_the_box()
    {
        var answer = LocateAnswerParser.Parse("""{"pick": null, "box_2d":[100,200,300,400],"role":"Button","label":"OK"}""", BoxFormat.YxGemini, 1000, 500, Marked);

        answer.ShouldBeOfType<Boxed>().Element.Bounds.ShouldBe(new ScreenRect(200, 50, 200, 100));
    }

    // A model that fills in every key with null for the ones it doesn't use.
    [Fact]
    public void Null_picks_and_boxes_are_left_out()
    {
        LocateAnswerParser.Parse("""{"pick": null, "box_2d": null, "found": false, "reason": "No such button"}""", BoxFormat.YxGemini, 1000, 500, Marked)
            .ShouldBe(new NotThere("No such button"));
        LocateAnswerParser.Parse("""{"pick": null, "bbox_2d": null, "gave_up": true, "reason": "Loading"}""", BoxFormat.XyQwen, 1000, 500, Marked)
            .ShouldBe(new GaveUp("Loading"));
        LocateAnswerParser.Parse("""{"box_2d": null, "bbox_2d": [100,200,300,400]}""", BoxFormat.XyQwen, 1000, 500, Marked)
            .ShouldBeOfType<Boxed>();
    }

    [Fact]
    public void A_null_pick_alone_is_unreadable() =>
        LocateAnswerParser.Parse("""{"pick": null}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();

    [Fact]
    public void A_whole_number_written_with_a_point_is_a_pick()
    {
        LocateAnswerParser.Parse("""{"pick": 3.0}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBe(new Picked(3, ""));
        LocateAnswerParser.Parse("""{"pick": 2.5}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();
    }

    // The pick would click somewhere nobody chose, but the box is where the model sees the element: it is a box somewhere else.
    [Theory]
    [InlineData("""{"pick": 7, "box_2d":[100,200,300,400],"role":"Button","label":"OK"}""")]
    [InlineData("""{"pick": 2.5, "box_2d":[100,200,300,400],"role":"Button","label":"OK"}""")]
    [InlineData("""{"pick": "two", "box_2d":[100,200,300,400],"role":"Button","label":"OK"}""")]
    public void A_wrong_pick_next_to_a_box_is_the_box(string json) =>
        LocateAnswerParser.Parse(json, BoxFormat.YxGemini, 1000, 500, Marked)
            .ShouldBeOfType<Boxed>().Element.ShouldBe(new DetectedElement("Button", "OK", new ScreenRect(200, 50, 200, 100)));

    [Fact]
    public void A_wrong_pick_next_to_a_wrong_box_is_unreadable() =>
        LocateAnswerParser.Parse("""{"pick": 7, "box_2d":[100,200,1300,400]}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();

    [Fact]
    public void A_marked_pick_next_to_a_box_is_the_pick() =>
        LocateAnswerParser.Parse("""{"pick": 2, "box_2d":[100,200,300,400]}""", BoxFormat.YxGemini, 1000, 500, Marked).ShouldBe(new Picked(2, ""));

    [Theory]
    [InlineData("TextBox", "Edit")]
    [InlineData("text box", "Edit")]
    [InlineData("edit", "Edit")]
    [InlineData("Input", "Edit")]
    [InlineData("TextField", "Edit")]
    [InlineData("SearchBox", "Edit")]
    [InlineData("textarea", "Document")]
    [InlineData("dropdown", "ComboBox")]
    [InlineData("Select", "ComboBox")]
    [InlineData("button", "Button")]
    [InlineData("checkbox", "CheckBox")]
    [InlineData("Switch", "CheckBox")]
    [InlineData("MENUITEM", "MenuItem")]
    [InlineData("Toolbar", "Toolbar")]

    // A box the model drew is never a line VERA read: "Text" is the role of those lines, so text the model points at is something to click.
    [InlineData("Text", "Button")]
    [InlineData("label", "Button")]
    [InlineData("StaticText", "Button")]
    [InlineData("static text", "Button")]
    [InlineData("ReadText", "Button")]
    public void The_role_a_model_writes_is_turned_into_a_known_name(string written, string role)
    {
        var answer = LocateAnswerParser.Parse($$"""{"box_2d":[100,200,300,400],"role":"{{written}}"}""", BoxFormat.YxGemini, 1000, 500, Marked);

        answer.ShouldBeOfType<Boxed>().Element.Role.ShouldBe(role);
    }

    // Text the model points at when a field is wanted is the field's label or placeholder: the box is the field.
    [Theory]
    [InlineData("Text")]
    [InlineData("label")]
    [InlineData("static text")]
    [InlineData("ReadText")]
    public void Text_the_model_points_at_gets_the_default_role(string written) =>
        LocateAnswerParser.Parse($$"""{"box_2d":[100,200,300,400],"role":"{{written}}"}""", BoxFormat.YxGemini, 1000, 500, Marked, "Edit")
            .ShouldBeOfType<Boxed>().Element.Role.ShouldBe("Edit");

    [Fact]
    public void A_box_without_a_role_gets_the_default_role()
    {
        LocateAnswerParser.Parse("""{"box_2d":[100,200,300,400]}""", BoxFormat.YxGemini, 1000, 500, Marked, "Edit")
            .ShouldBeOfType<Boxed>().Element.Role.ShouldBe("Edit");
    }

    [Theory]
    [InlineData("I can't see it.")]
    [InlineData("""{"answer": "the Save button"}""")]
    public void Anything_else_is_unreadable(string text) =>
        LocateAnswerParser.Parse(text, BoxFormat.YxGemini, 1000, 500, Marked).ShouldBeNull();
}
