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
    [InlineData("localhost", "localhost")]
    [InlineData("Localhost:5000", "localhost")]
    [InlineData("localhost/admin?x=1", "localhost")]
    [InlineData("127.0.0.1:8080", "127.0.0.1")]
    [InlineData("192.168.0.1/admin", "192.168.0.1")]
    [InlineData("http://10.0.0.5", "10.0.0.5")]
    [InlineData("1.2.3.4", null)]
    [InlineData("localhost is down", null)]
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

    [Theory]
    [InlineData("https://shop.ro/reset?token=1 - Google Chrome", "shop.ro - Google Chrome")]
    [InlineData("link \"https://ana:pw@shop.ro:8080/a\" and shop.ro?q=1", "link \"shop.ro:8080\" and shop.ro")]
    [InlineData("localhost:5000/a?b=c", "localhost:5000")]
    [InlineData("192.168.0.1/admin", "192.168.0.1")]
    [InlineData("file:///C:/Users/ana/a.html", "an address")]
    [InlineData("Delete notes.txt? and/or 12:30/13:30", "Delete notes.txt? and/or 12:30/13:30")]
    [InlineData("en.wikipedia.org", "en.wikipedia.org")]
    [InlineData("", "")]
    public void Full_addresses_are_cut_to_their_site(string text, string cut) => PageAddresses.CutToSites(text).ShouldBe(cut);
}
