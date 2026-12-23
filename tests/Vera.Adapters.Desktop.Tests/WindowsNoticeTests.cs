namespace Vera.Adapters.Desktop.Tests;

public sealed class WindowsNoticeTests
{
    // Windows takes 63 characters for the title and 255 for the text; a longer one would show nothing at all.
    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("abcde", "abcde")]
    [InlineData("abcdef", "abcde")]
    [InlineData("abcd🙂", "abcd")]
    [InlineData("abc🙂f", "abc🙂")]
    [InlineData("", "")]
    public void A_text_that_is_too_long_is_cut(string text, string cut) => WindowsNotice.Cut(text, 5).ShouldBe(cut);
}
