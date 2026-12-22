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
    public void A_box_a_little_past_the_edge_is_kept_inside_the_image()
    {
        var list = DetectionAnswerParser.Parse("""[{"role":"Button","label":"Close","box_2d":[-2,950,40,1004]}]""", 100, 100, 10);

        list.ShouldNotBeNull().Single().Bounds.ShouldBe(new ScreenRect(95, 0, 5, 4));
    }

    [Theory]
    [InlineData("[500,500,100,100]")]
    [InlineData("[0,0,1200,500]")]
    [InlineData("[0,0,1,1]")]
    public void A_bad_box_is_dropped(string box) =>
        DetectionAnswerParser.Parse($$"""[{"role":"Button","label":"a","box_2d":{{box}}}]""", 100, 100, 10).ShouldNotBeNull().ShouldBeEmpty();

    [Theory]
    [InlineData("Hyperlink", "Hyperlink")]
    [InlineData("slider", "Slider")]
    [InlineData("Document", "Document")]
    [InlineData("Link", "Hyperlink")]
    [InlineData("Text", "Button")]
    [InlineData("label", "Button")]
    [InlineData("StaticText", "Button")]
    [InlineData("ReadText", "Button")]
    public void Only_the_detectors_roles_are_kept(string given, string expected) =>
        DetectionAnswerParser.Parse($$"""[{"role":"{{given}}","label":"x","box_2d":[0,0,500,500]}]""", 100, 100, 10)
            .ShouldNotBeNull().Single().Role.ShouldBe(expected);

    [Fact]
    public void An_unknown_role_becomes_Button()
    {
        var list = DetectionAnswerParser.Parse("""[{"role":"Gizmo","label":"x","box_2d":[0,0,500,500]}]""", 100, 100, 10);

        list.ShouldNotBeNull().Single().Role.ShouldBe("Button");
    }

    [Theory]
    [InlineData("TextArea", "Document")]
    [InlineData("text area", "Document")]
    [InlineData("TextBox", "Edit")]
    [InlineData("text_field", "Edit")]
    [InlineData("Input", "Edit")]
    [InlineData("SearchBox", "Edit")]
    [InlineData("Dropdown", "ComboBox")]
    [InlineData("TextField", "Edit")]
    [InlineData("SearchField", "Edit")]
    [InlineData("EditBox", "Edit")]
    [InlineData("InputField", "Edit")]
    [InlineData("Select", "ComboBox")]
    [InlineData("Switch", "CheckBox")]
    [InlineData("Link", "Hyperlink")]
    public void Another_word_for_a_kind_becomes_VERAs_role(string given, string expected) =>
        DetectionAnswerParser.Parse($$"""[{"role":"{{given}}","label":"x","box_2d":[0,0,500,500]}]""", 100, 100, 10)
            .ShouldNotBeNull().Single().Role.ShouldBe(expected);

    // Notepad's page, as Gemini Flash Lite gave it: typing into it was refused, because a button can't take text.
    [Theory]
    [InlineData("Document")]
    [InlineData("Text editor area")]
    public void A_big_writing_area_called_a_Button_is_a_Document(string label) =>
        DetectionAnswerParser.Parse($$"""[{"role":"Button","label":"{{label}}","box_2d":[101,2,998,998]}]""", 961, 980, 10)
            .ShouldNotBeNull().Single().Role.ShouldBe("Document");

    [Theory]
    [InlineData("Document", "[10,10,60,200]")]
    [InlineData("Start game", "[0,0,1000,1000]")]
    public void A_small_button_or_one_not_for_text_stays_a_Button(string label, string box) =>
        DetectionAnswerParser.Parse($$"""[{"role":"Button","label":"{{label}}","box_2d":{{box}}}]""", 961, 980, 10)
            .ShouldNotBeNull().Single().Role.ShouldBe("Button");

    [Fact]
    public void Only_max_elements_are_kept()
    {
        var items = string.Join(",", Enumerable.Range(0, 5).Select(i => $$"""{"role":"Button","label":"b{{i}}","box_2d":[0,0,500,500]}"""));

        DetectionAnswerParser.Parse($"[{items}]", 100, 100, 3).ShouldNotBeNull().Count.ShouldBe(3);
    }
}
