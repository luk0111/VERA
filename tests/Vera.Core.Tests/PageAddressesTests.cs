namespace Vera.Core.Tests;

public class PageAddressesTests
{
    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Cat?x=1", "en.wikipedia.org")]
    [InlineData("www.emag.ro/cart", "emag.ro")]
    [InlineData("HTTPS://WWW.Emag.RO", "emag.ro")]
    [InlineData("en.wikipedia.org", "en.wikipedia.org")]
    [InlineData(" example.com:8080?q=1 ", "example.com")]
    [InlineData("http://localhost:5000/a", "localhost")]
    [InlineData("chrome-error://chromewebdata/", "chromewebdata")]
    [InlineData("pisici", null)]
    [InlineData("cat.", null)]
    [InlineData("a@b.ro", null)]
    [InlineData("Search Google or type a URL", null)]
    [InlineData("see emag.ro", null)]
    [InlineData("3.5", null)]
    [InlineData("about:blank", null)]
    [InlineData("file:///C:/a.html", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_host_of_an_address(string? text, string? host) => PageAddresses.HostOf(text).ShouldBe(host);
}
