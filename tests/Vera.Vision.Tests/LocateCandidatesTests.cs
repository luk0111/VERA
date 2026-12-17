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
    public void Other_roles_are_not_candidates()
    {
        LocateCandidates.Match([Line(1, "Save", role: "Button")], "Save").ShouldBeEmpty();
    }

    [Fact]
    public void The_window_itself_is_not_a_candidate()
    {
        LocateCandidates.Match([Line(0, "Save")], "Save").ShouldBeEmpty();
    }
}
