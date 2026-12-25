namespace Vera.Application.Tests;

public sealed class TesterNoticesTests
{
    [Fact]
    public void A_notice_is_shown_once()
    {
        var notices = new TesterNotices();

        notices.Tell("Text can't be read on this computer.");

        notices.Take().ShouldBe(["Text can't be read on this computer."]);
        notices.Take().ShouldBeEmpty();
    }

    // Each read makes a new reader that tells again; the tester has read it already.
    [Fact]
    public void The_same_notice_told_again_is_not_shown_again()
    {
        var notices = new TesterNotices();
        notices.Tell("Text can't be read on this computer.");
        notices.Take();

        notices.Tell("Text can't be read on this computer.");
        notices.Tell("Something else.");

        notices.Take().ShouldBe(["Something else."]);
    }

    [Fact]
    public void Nothing_told_shows_nothing() => new TesterNotices().Take().ShouldBeEmpty();
}
