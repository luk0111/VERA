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

    // A "menu" may be the button that opens one, and an "option" a line of an open dropdown.
    [InlineData("menu", null)]
    [InlineData("option", null)]
    public void A_models_word_becomes_VERAs_role(string? word, string? role) =>
        UiKnowledge.Default.RoleOf(word).ShouldBe(role);

    [Fact]
    public void Only_fields_writing_areas_and_dropdowns_take_text() =>
        UiKnowledge.Default.Objects.Where(o => o.TakesText).Select(o => o.Role)
            .ShouldBe(["Edit", "Document", "ComboBox"], ignoreOrder: true);

    [Fact]
    public void The_kinds_that_come_with_VERA_keep_their_role_and_size_limits() =>
        UiKnowledge.Default.Objects.Select(o => (o.Id, o.Role, o.MinShare, o.MaxShare)).ShouldBe(
        [
            ("button", "Button", null, 0.25),
            ("check-box", "CheckBox", null, 0.10),
            ("dropdown", "ComboBox", null, 0.25),
            ("link", "Hyperlink", null, null),
            ("list-item", "ListItem", null, null),
            ("menu-item", "MenuItem", null, 0.25),
            ("radio-button", "RadioButton", null, 0.10),
            ("slider", "Slider", null, 0.25),
            ("tab", "TabItem", null, 0.10),
            ("text-field", "Edit", null, null),
            ("writing-area", "Document", 0.02, null),
        ], ignoreOrder: true);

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
    [InlineData("""{ "id": "b", "roles": ["Edit"], "modelWords": [null], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "testerWords": [null], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "testerWords": [" "], "can": [], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "can": [null], "looksLike": "x" }""")]
    [InlineData("""{ "id": "b", "roles": ["Edit"], "can": [""], "looksLike": "x" }""")]
    public void A_file_that_isnt_right_is_named(string json) =>
        Should.Throw<FormatException>(() => UiKnowledge.Read([("good.json", Good), ("bad.json", json)], []))
            .Message.ShouldStartWith("bad.json");
}
