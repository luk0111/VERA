namespace Vera.Knowledge.Tests;

public class ObjectKindTests
{
    private const string Good = """{ "id": "a", "roles": ["Button"], "modelWords": ["knob"], "can": ["click"], "looksLike": "x" }""";

    [Theory]
    [InlineData("Button")]
    [InlineData("SplitButton")]
    [InlineData("Edit")]
    [InlineData("Document")]
    [InlineData("ComboBox")]
    [InlineData("CheckBox")]
    [InlineData("RadioButton")]
    [InlineData("Hyperlink")]
    [InlineData("MenuItem")]
    [InlineData("TabItem")]
    [InlineData("ListItem")]
    [InlineData("Slider")]
    public void Every_role_VERA_knows_has_a_kind(string role) =>
        UiKnowledge.Default.KindOf(role).ShouldNotBeNull().Roles.ShouldContain(role);

    [Theory]
    [InlineData("TextArea", "Document")]
    [InlineData("text_field", "Edit")]
    [InlineData("drop-down", "ComboBox")]
    [InlineData("Link", "Hyperlink")]
    [InlineData("Gizmo", null)]
    [InlineData(null, null)]
    public void A_models_word_becomes_VERAs_role(string? word, string? role) =>
        UiKnowledge.Default.RoleOf(word).ShouldBe(role);

    [Fact]
    public void Only_fields_writing_areas_and_dropdowns_take_text() =>
        UiKnowledge.Default.Objects.Where(o => o.TakesText).Select(o => o.Role)
            .ShouldBe(["Edit", "Document", "ComboBox"], ignoreOrder: true);

    [Theory]
    [InlineData("{ \"id\": ")]
    [InlineData("null")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "can": [], "looksLike": "x", "colour": "red" }""")]
    [InlineData("""{ "roles": ["Edit"], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": [], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": [null], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "can": [] }""")]
    [InlineData("""{ "id": "b", "roles": ["Button"], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "modelWords": ["Kn-ob"], "can": [], "looksLike": "x" }""")]
    public void A_file_that_isnt_right_is_named(string json) =>
        Should.Throw<FormatException>(() => UiKnowledge.Read([("good.json", Good), ("bad.json", json)]))
            .Message.ShouldStartWith("bad.json");
}
