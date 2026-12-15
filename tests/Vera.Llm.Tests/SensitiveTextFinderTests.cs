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

    // What Windows OCR in English read on Luca's PC (15 Dec): "ä" for "ă", values split from their keyword, card groups apart, "R049" for "RO49".
    [Fact]
    public void A_password_read_with_a_different_accent_is_covered() =>
        SensitiveTextFinder.Find([L("parolä: test123", 0, 0, 150)], NoWords).ShouldHaveSingleItem();

    [Fact]
    public void A_value_read_apart_on_the_same_row_is_covered()
    {
        var r = SensitiveTextFinder.Find([L("AWB:", 0, 0, 40), L("1234567890", 50, 1, 100), L("Help", 600, 0, 40)], NoWords).ShouldHaveSingleItem();
        r.ShouldBe(new ScreenRect(50, 1, 100, 20));
    }

    [Fact]
    public void A_text_value_apart_on_the_same_row_needs_a_colon() =>
        SensitiveTextFinder.Find([L("Password", 0, 0, 80), L("Reset", 90, 0, 50)], NoWords).ShouldBeEmpty();

    [Fact]
    public void Card_groups_read_apart_are_covered_together()
    {
        var r = SensitiveTextFinder.Find(
            [L("Card", 0, 0, 40), L("5555", 50, 0, 40), L("5555", 100, 0, 40), L("5555", 150, 0, 40), L("4444", 200, 0, 40)], NoWords).ShouldHaveSingleItem();
        r.ShouldBe(new ScreenRect(50, 0, 190, 20));
    }

    [Fact]
    public void Numbers_on_rows_apart_are_not_joined() =>
        SensitiveTextFinder.Find([L("5555", 50, 0, 40), L("5555", 100, 0, 40), L("5555", 50, 30, 40), L("4444", 100, 30, 40)], NoWords).ShouldBeEmpty();

    [Fact]
    public void An_iban_with_letters_read_as_digits_is_covered_whole()
    {
        var areas = SensitiveTextFinder.Find([L("Cont R049 AAAA 1831 0075 9384 0000", 0, 0, 340)], NoWords);
        areas.ShouldContain(r => r.X <= 50 && r.X + r.Width >= 330);
    }

    [Fact]
    public void Iban_read_with_a_one_is_still_a_keyword() =>
        SensitiveTextFinder.Find([L("1BAN R049 AAAA 1B31 0075 9384", 0, 0, 300)], NoWords).ShouldNotBeEmpty();

    [Fact]
    public void The_notepad_test_as_windows_read_it()
    {
        // Rows of the 15 Dec test, pieces as Windows OCR (en-US) split them; boxes made up, 10 px a character.
        ScreenText P(string text, int x, int row) => L(text, x, row * 30, text.Length * 10, 20);
        ScreenText[] lines =
        [
            P("x", 0, 0), P("File", 40, 0), P("Edit", 100, 0), P("AWB 1234567890", 200, 0), P("View", 400, 0),
            P("AWB:", 0, 1), P("1234567890", 50, 1),
            P("parolä: test123", 0, 2),
            P("CNP 1960101410019", 0, 3),
            P("IBAN R049 AAAA 1831 0075 9384 0000", 0, 4),
            P("cod client: ABC-77", 0, 5),
            P("Total 1.234,56", 0, 6), P("lei", 150, 6),
            P("parolä nouä", 0, 7),
            P("Email address", 0, 8),
            P("19 20 21 22 23", 0, 9), P("24 251", 150, 9),
            P("Ln 10, col 21", 0, 10), P("194 characters", 200, 10), P("UTF-8", 400, 10),
        ];

        var rows = SensitiveTextFinder.Find(lines, ["cod client"]).Select(r => r.Y / 30).ToHashSet();

        rows.ShouldBe(new HashSet<int> { 0, 1, 2, 3, 4, 5 }, ignoreOrder: true);
        SensitiveTextFinder.Find(lines, ["cod client"]).ShouldAllBe(r => !(r.Y == 0 && r.X < 200) && !(r.Y == 0 && r.X >= 400));
    }

    [Fact]
    public void Empty_lines_are_skipped() => SensitiveTextFinder.Find([L("", 0, 0, 0, 0)], NoWords).ShouldBeEmpty();
}
