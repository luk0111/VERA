using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

/// <summary>All numbers and addresses here are made up.</summary>
public sealed class SensitiveShapesTests
{
    [Theory]
    [InlineData("CNP 1960101410019", true)]
    [InlineData("Order 1960101410018", false)]
    [InlineData("RO49 AAAA 1B31 0075 9384 0000", true)]
    [InlineData("RO49AAAA1B3100759384000X", false)]
    [InlineData("RO49 AAAA 1B31 0075 9384 0001", true)] // grouped in fours: kept even with a bad check digit, as OCR misreads letters
    [InlineData("4111 1111 1111 1111", true)]
    [InlineData("4111 1111 1111 1112", false)]
    [InlineData("jane.doe@example.com", true)]
    [InlineData("+40 712 345 678", true)]
    [InlineData("2026-12-15 14:03", false)]
    [InlineData("Total 1.234,56 lei", false)]
    [InlineData("Inbox (79)", false)]
    public void Shapes_are_found_only_when_valid(string line, bool found) =>
        (SensitiveShapes.FindIn(line).Count > 0).ShouldBe(found);

    [Theory]
    [InlineData("19 20 21 22 23 24 25")]
    [InlineData("5901234123457")]
    [InlineData("12 13 14 15 16 17 18")]
    public void Calendar_rows_and_barcodes_are_not_cards(string line) => SensitiveShapes.FindIn(line).ShouldBeEmpty();

    [Theory]
    [InlineData("4111111111111111")]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("3782 822463 10005")]
    public void Cards_in_their_usual_groups_are_found(string line) => SensitiveShapes.FindIn(line).ShouldHaveSingleItem();

    [Fact]
    public void An_iban_followed_by_words_is_found_whole()
    {
        const string line = "Cont: RO49 AAAA 1B31 0075 9384 0000 lei";
        var (start, length) = SensitiveShapes.FindIn(line).ShouldHaveSingleItem();
        line.Substring(start, length).ShouldBe("RO49 AAAA 1B31 0075 9384 0000");
    }

    [Fact]
    public void A_shape_gives_its_place_in_the_line()
    {
        const string line = "Contact jane.doe@example.com now";
        var (start, length) = SensitiveShapes.FindIn(line).ShouldHaveSingleItem();
        line.Substring(start, length).ShouldBe("jane.doe@example.com");
    }

    [Theory]
    [InlineData("1960101410019", true)]
    [InlineData("0960101410019", false)]
    [InlineData("196010141001", false)]
    public void Cnp_check(string digits, bool valid) => SensitiveShapes.IsCnp(digits).ShouldBe(valid);
}
