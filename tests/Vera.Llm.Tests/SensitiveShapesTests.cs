using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

/// <summary>All numbers and addresses here are made up.</summary>
public sealed class SensitiveShapesTests
{
    [Theory]
    [InlineData("CNP 1960101410019", true)]
    [InlineData("Order 1960101410018", false)]
    [InlineData("RO49 AAAA 1B31 0075 9384 0000", true)]
    [InlineData("RO49 AAAA 1B31 0075 9384 0001", false)]
    [InlineData("4111 1111 1111 1111", true)]
    [InlineData("4111 1111 1111 1112", false)]
    [InlineData("jane.doe@example.com", true)]
    [InlineData("+40 712 345 678", true)]
    [InlineData("2026-12-15 14:03", false)]
    [InlineData("Total 1.234,56 lei", false)]
    [InlineData("Inbox (79)", false)]
    public void Shapes_are_found_only_when_valid(string line, bool found) =>
        (SensitiveShapes.FindIn(line).Count > 0).ShouldBe(found);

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
