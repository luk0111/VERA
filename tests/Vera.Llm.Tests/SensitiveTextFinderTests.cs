using Vera.Core;
using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

/// <summary>All numbers here are made up.</summary>
public sealed class SensitiveTextFinderTests
{
    private static readonly string[] NoWords = [];

    private static ScreenText L(string text, int x, int y, int width = 200, int height = 20) => new(text, new ScreenRect(x, y, width, height), 1);

    [Fact]
    public void The_value_after_a_keyword_is_covered_to_the_end_of_the_line()
    {
        var r = SensitiveTextFinder.Find([L("AWB: 1234567890", 0, 0, 150)], NoWords).ShouldHaveSingleItem();
        r.X.ShouldBeInRange(40, 60);
        (r.X + r.Width).ShouldBe(150);
        r.Y.ShouldBe(0);
        r.Height.ShouldBe(20);
    }

    [Fact]
    public void A_value_on_the_next_line_is_covered() =>
        SensitiveTextFinder.Find([L("Parolă", 10, 0, 60), L("hunter2", 10, 25, 70)], NoWords).ShouldHaveSingleItem().Y.ShouldBe(25);

    [Fact]
    public void A_number_keyword_without_a_digit_covers_nothing() =>
        SensitiveTextFinder.Find([L("AWB: pending", 0, 0)], NoWords).ShouldBeEmpty();

    [Fact]
    public void A_lone_keyword_covers_nothing() =>
        SensitiveTextFinder.Find([L("Password", 0, 0), L(" ", 0, 25)], NoWords).ShouldBeEmpty();

    [Fact]
    public void A_keyword_on_the_last_line_covers_nothing() =>
        SensitiveTextFinder.Find([L("Password", 0, 0)], NoWords).ShouldBeEmpty();

    [Fact]
    public void A_next_line_far_to_the_side_is_not_taken() =>
        SensitiveTextFinder.Find([L("AWB", 0, 0, 40), L("1234567890", 400, 25, 100)], NoWords).ShouldBeEmpty();

    [Fact]
    public void A_long_next_line_is_not_taken() =>
        SensitiveTextFinder.Find([L("Password", 0, 0, 80), L("Use at least 8 letters, a digit and a sign, and keep it safe", 0, 25, 500)], NoWords).ShouldBeEmpty();

    [Theory]
    [InlineData("Total 1.234,56 lei")]
    [InlineData("2026-12-15")]
    [InlineData("14:03")]
    [InlineData("Inbox (79)")]
    public void Ordinary_numbers_are_not_covered(string text) => SensitiveTextFinder.Find([L(text, 0, 0)], NoWords).ShouldBeEmpty();

    [Fact]
    public void A_shape_covers_only_its_part_of_the_line()
    {
        var r = SensitiveTextFinder.Find([L("Contact jane.doe@example.com now", 0, 0, 320)], NoWords).ShouldHaveSingleItem();
        r.X.ShouldBeGreaterThan(60);
        (r.X + r.Width).ShouldBeLessThan(300);
    }

    [Fact]
    public void A_company_word_covers_its_value() =>
        SensitiveTextFinder.Find([L("Cod client: ABC-77", 0, 0)], ["cod client"]).ShouldHaveSingleItem();

    [Theory]
    [InlineData("Parolă nouă")]
    [InlineData("Parola curentă")]
    [InlineData("Adresa de livrare")]
    [InlineData("Email address")]
    [InlineData("Password reset")]
    [InlineData("Token expired")]
    [InlineData("Salariu brut")]
    [InlineData("Forgot password?")]
    [InlineData("PIN required")]
    public void A_label_made_of_a_keyword_and_words_is_not_covered(string text) =>
        SensitiveTextFinder.Find([L(text, 0, 0)], NoWords).ShouldBeEmpty();

    [Theory]
    [InlineData("Parolă: abc")]
    [InlineData("Token = x9f3")]
    [InlineData("PIN 1234")]
    public void A_text_value_after_a_colon_or_a_number_after_PIN_is_covered(string text) =>
        SensitiveTextFinder.Find([L(text, 0, 0)], NoWords).ShouldHaveSingleItem();

    [Fact]
    public void A_button_under_a_label_is_not_covered() =>
        SensitiveTextFinder.Find([L("Email", 10, 0, 50), L("Submit", 10, 25, 60)], NoWords).ShouldBeEmpty();

    [Fact]
    public void A_subtitle_under_a_heading_is_not_covered() =>
        SensitiveTextFinder.Find([L("Password", 10, 0, 80), L("Enter your password to continue", 10, 25, 250)], NoWords).ShouldBeEmpty();

    [Fact]
    public void Any_value_under_a_label_with_a_colon_is_covered() =>
        SensitiveTextFinder.Find([L("Adresa:", 10, 0, 70), L("Str. Lalelelor 3", 10, 25, 150)], NoWords).ShouldHaveSingleItem().Y.ShouldBe(25);

    [Fact]
    public void Empty_lines_are_skipped() => SensitiveTextFinder.Find([L("", 0, 0, 0, 0)], NoWords).ShouldBeEmpty();
}
