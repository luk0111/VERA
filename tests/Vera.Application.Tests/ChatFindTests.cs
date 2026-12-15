namespace Vera.Application.Tests;

public sealed class ChatFindTests
{
    [Theory]
    [InlineData("find the search button", "the search button")]
    [InlineData("find the promotions button and send me a screenshot", "the promotions button")]
    [InlineData("find the cart and show me a screenshot of it", "the cart")]
    [InlineData("Find the login link, then take a screenshot.", "the login link")]
    [InlineData("find the menu and screenshot it", "the menu")]
    [InlineData("Find the cat.", "the cat")]
    [InlineData("find a \"Save\" button", "a \"Save\" button")]
    [InlineData("find the text field", "the text field")]
    [InlineData("find the File menu", "the File menu")]
    [InlineData("find the Issues tab", "the Issues tab")]
    [InlineData("find the Problems panel", "the Problems panel")]
    [InlineData("find the Terms and Conditions link", "the Terms and Conditions link")]
    [InlineData("find the Check out button", "the Check out button")]
    [InlineData("find the open button", "the open button")]
    [InlineData("find promotions button and screenshot it", "promotions button")]
    [InlineData("find Search field", "Search field")]
    [InlineData("find login link", "login link")]
    public void A_short_find_shows_where_it_is(string message, string what) => ChatFind.Asked(message).ShouldBe(what);

    [Theory]
    [InlineData("find the cat, scroll if you have to")]
    [InlineData("find the orange cat even if you have to scroll")]
    [InlineData("find the cat and click it")]
    [InlineData("find the search field, then type cats")]
    [InlineData("find the Save button and check that it works")]
    [InlineData("find the price in the file")]
    [InlineData("find a bug")]
    [InlineData("find out why login fails")]
    [InlineData("find bugs in the cart")]
    [InlineData("find cheap tea")]
    [InlineData("find the problem with logging in")]
    [InlineData("find a way to check that login works")]
    [InlineData("find the save button?")]
    [InlineData("find out which app this is")]
    [InlineData("what does find the button do")]
    [InlineData("find cats on wikipedia")]
    public void Anything_more_is_for_the_model(string message) => ChatFind.Asked(message).ShouldBeNull();

    [Fact]
    public void A_find_block_is_read() => ChatFind.FromReply("Sure.\n<find>the login button</find>").ShouldBe("the login button");

    [Fact]
    public void No_find_block_gives_null() => ChatFind.FromReply("Sure.").ShouldBeNull();
}
