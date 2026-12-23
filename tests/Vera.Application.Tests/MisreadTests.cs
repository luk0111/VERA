namespace Vera.Application.Tests;

public sealed class MisreadTests
{
    [Theory]
    [InlineData("wikipediaorg", "wikipediaorg", true)]
    [InlineData("qwwwwlkipediaorq", "wikipediaorg", true)]
    [InlineData("wikipedia", "wikipediaorg", false)]
    [InlineData("google", "wikipediaorg", false)]
    [InlineData("cots", "cats", false)]
    [InlineData("mycats", "cats", true)]
    [InlineData("", "cats", false)]
    [InlineData("anything", "", true)]
    public void One_wrong_letter_in_five_is_still_the_same_text(string read, string text, bool isIn) => Misread.IsIn(read, text).ShouldBe(isIn);
}
