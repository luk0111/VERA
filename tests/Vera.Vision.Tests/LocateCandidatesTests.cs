using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Vision.Tests;

public sealed class LocateCandidatesTests
{
    private static UiElement Line(int id, string text, int x = 10, int y = 10, string role = VisionRoles.ReadText) =>
        new(id, role, text, new ScreenRect(x, y, 80, 20), true, $"ocr:{id}", Source: ElementSource.Vision);

    [Fact]
    public void A_line_that_contains_the_name_is_a_candidate()
    {
        var found = LocateCandidates.Match([Line(1, "Save changes"), Line(2, "Cancel")], "the Save button");

        found.Select(e => e.Name).ShouldBe(["Save changes"]);
    }

    [Fact]
    public void Case_and_diacritics_are_ignored()
    {
        LocateCandidates.Match([Line(1, "SALVEAZĂ")], "salveaza").Count.ShouldBe(1);
    }

    [Fact]
    public void Windows_ocr_a_umlaut_matches_a_breve()
    {
        LocateCandidates.Match([Line(1, "Salveazä")], "Salvează").Count.ShouldBe(1);
    }

    [Fact]
    public void A_word_split_in_two_by_ocr_still_matches()
    {
        LocateCandidates.Match([Line(1, "Sal veaza")], "Salvează").Count.ShouldBe(1);
    }

    [Fact]
    public void Two_same_lines_are_both_candidates()
    {
        var found = LocateCandidates.Match([Line(1, "Save", 200, 50), Line(2, "Save", 20, 50)], "Save");

        found.Select(e => e.Id).ShouldBe([2, 1]);
    }

    [Fact]
    public void At_most_eight_candidates()
    {
        var lines = Enumerable.Range(1, 12).Select(i => Line(i, "Save", 10, i * 30)).ToList();

        LocateCandidates.Match(lines, "Save").Count.ShouldBe(8);
    }

    [Fact]
    public void Other_roles_are_not_candidates_while_there_are_read_lines()
    {
        LocateCandidates.Match([Line(1, "Save", role: "Button"), Line(2, "Saved", 10, 50)], "Save").Select(e => e.Id).ShouldBe([2]);
    }

    [Theory]
    [InlineData("text \"Save\"")]
    [InlineData("button \"Save\"")]
    [InlineData("the \"Save\" button")]
    [InlineData("\"Save\"")]
    public void The_forms_Describe_and_testers_write_find_the_line(string description)
    {
        LocateCandidates.Match([Line(1, "Save"), Line(2, "Cancel")], description).Select(e => e.Id).ShouldBe([1]);
    }

    // Describe writes the role first ("text field \"Email\""), and so do some testers.
    [Theory]
    [InlineData("text field Email", "Email")]
    [InlineData("the text box \"Name\"", "Name")]
    [InlineData("input field Email", "Email")]
    [InlineData("search box Products", "Products")]
    [InlineData("edit box Find", "Find")]
    [InlineData("check box Remember me", "Remember me")]
    [InlineData("combo box Country", "Country")]
    public void A_role_of_two_words_before_the_name_is_taken_off(string description, string line)
    {
        LocateCandidates.Match([Line(1, line), Line(2, "Text"), Line(3, "Field"), Line(4, "Box")], description).Select(e => e.Id).ShouldBe([1]);
    }

    [Theory]
    [InlineData("the Email text field", "Email")]
    [InlineData("Name text box", "Name")]
    [InlineData("the Email input field", "Email")]
    [InlineData("Remember me check box", "Remember me")]
    [InlineData("the Country combo box", "Country")]
    [InlineData("Notes text area", "Notes")]
    [InlineData("the Find edit box", "Find")]
    [InlineData("the Products search box", "Products")]
    public void A_role_of_two_words_is_taken_off_the_name(string description, string line)
    {
        // Taken off a word at a time, "Email text field" would look for "email text", which no line says alone.
        LocateCandidates.Match([Line(1, "Emails and texts", 10, 50), Line(2, line)], description).Select(e => e.Id).First().ShouldBe(2);
        LocateCandidates.Match([Line(2, line)], description).Select(e => e.Id).ShouldBe([2]);
    }

    [Fact]
    public void An_exact_line_comes_before_a_line_that_only_contains_the_name()
    {
        var lines = Enumerable.Range(1, 10).Select(i => Line(i, "Look and book", 10, i * 20)).ToList();
        lines.Add(Line(11, "OK", 500, 900));

        var found = LocateCandidates.Match(lines, "OK button");

        found.Count.ShouldBe(8);
        found[0].Id.ShouldBe(11);
    }

    [Fact]
    public void A_whole_word_comes_before_a_part_of_a_word()
    {
        var found = LocateCandidates.Match([Line(1, "Token", 10, 10), Line(2, "Press OK now", 10, 200)], "OK");

        found.Select(e => e.Id).ShouldBe([2, 1]);
    }

    [Fact]
    public void A_short_name_doesnt_match_across_words()
    {
        LocateCandidates.Match([Line(1, "Go Kart")], "OK").ShouldBeEmpty();
    }

    [Fact]
    public void Without_read_lines_the_detected_elements_whose_name_matches_are_candidates()
    {
        UiElement[] elements =
        [
            new(0, "Window", "App", new ScreenRect(0, 0, 500, 500), true, "window"),
            new(1, "Button", "Save", new ScreenRect(10, 10, 50, 20), true, "vision:1", Source: ElementSource.Vision),
            new(2, "Button", "Cancel", new ScreenRect(80, 10, 50, 20), true, "vision:2", Source: ElementSource.Vision),
            new(3, "Button", "Save", new ScreenRect(10, 60, 50, 20), true, "Button:Save"),
        ];

        LocateCandidates.Match(elements, "the Save button").Select(e => e.Id).ShouldBe([1]);
    }

    [Fact]
    public void The_window_itself_is_not_a_candidate()
    {
        LocateCandidates.Match([Line(0, "Save")], "Save").ShouldBeEmpty();
    }

    // "File Edit Selection View" is one line to OCR: clicking its middle would click "Selection".
    private static readonly IReadOnlyList<TextPiece> MenuWords =
    [
        new(0, 4, new ScreenRect(10, 10, 30, 16)), new(5, 4, new ScreenRect(50, 10, 30, 16)),
        new(10, 9, new ScreenRect(90, 10, 70, 16)), new(20, 4, new ScreenRect(170, 10, 30, 16)),
    ];

    [Theory]
    [InlineData("File", 0, 0)]
    [InlineData("the File menu", 0, 0)]
    [InlineData("edit selection", 1, 2)]
    [InlineData("\"View\"", 3, 3)]
    public void The_words_a_description_names_are_found_in_a_line(string description, int first, int last)
    {
        LocateCandidates.NamedWords("File Edit Selection View", MenuWords, description).ShouldBe((first, last));
    }

    [Theory]
    [InlineData("File Edit Selection View")]
    [InlineData("Fil")]
    [InlineData("Help")]
    [InlineData("")]
    public void A_description_of_the_whole_line_or_of_no_words_names_no_part(string description)
    {
        LocateCandidates.NamedWords("File Edit Selection View", MenuWords, description).ShouldBeNull();
    }

    [Fact]
    public void A_word_shown_twice_names_no_part()
    {
        IReadOnlyList<TextPiece> words = [new(0, 4, new ScreenRect(10, 10, 30, 16)), new(5, 4, new ScreenRect(50, 10, 30, 16)), new(10, 4, new ScreenRect(90, 10, 30, 16))];

        LocateCandidates.NamedWords("Save Open Save", words, "Save").ShouldBeNull();
    }

    [Fact]
    public void Punctuation_next_to_a_word_doesnt_matter()
    {
        IReadOnlyList<TextPiece> words = [new(0, 6, new ScreenRect(10, 10, 40, 16)), new(7, 2, new ScreenRect(60, 10, 20, 16))];

        LocateCandidates.NamedWords("Total: 42", words, "total").ShouldBe((0, 0));
    }
}
