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

    [Fact]
    public void With_nothing_shown_there_is_nothing_to_wait_for() =>
        new WindowsNotice().ClearAsync(TestContext.Current.CancellationToken).IsCompletedSuccessfully.ShouldBeTrue();

    // Shows a notification for a moment.
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Cleared_is_done_when_the_icon_is_gone()
    {
        var ct = TestContext.Current.CancellationToken;
        var notice = new WindowsNotice();
        notice.Show("VERA", "Gone in a moment");
        await Task.Delay(1000, ct);
        using var stop = new CancellationTokenSource();

        // Who stops waiting waits again the next time, unless the icon was faster.
        var stopped = notice.ClearAsync(stop.Token);
        await stop.CancelAsync();
        await Task.WhenAny(stopped);
        await notice.ClearAsync(ct);

        notice.ClearAsync(ct).IsCompletedSuccessfully.ShouldBeTrue();
    }
}
