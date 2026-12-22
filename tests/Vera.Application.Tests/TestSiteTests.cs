namespace Vera.Application.Tests;

public class TestSiteTests
{
    [Theory]
    [InlineData("wikipedia.org", "wikipedia.org")]
    [InlineData("WWW.Wikipedia.org", "wikipedia.org")]
    [InlineData("wikipedia.org/", "wikipedia.org")]
    [InlineData(" https://www.wikipedia.org/wiki/Cat ", "wikipedia.org")]
    [InlineData("http://en.wikipedia.org?q=a@b:1", "en.wikipedia.org")]
    [InlineData("my-shop.ro/cart#top", "my-shop.ro")]
    [InlineData("http://192.168.0.1/admin", "192.168.0.1")]
    public void An_address_gives_its_site(string address, string host) => TestSite.Read(address).ShouldBe(new TestSite(host));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("javascript:alert(1)")]
    [InlineData("wikipedia")]
    [InlineData("a b.ro")]
    [InlineData("wikipedi\u0430.org")] // a Cyrillic a
    [InlineData("https://wikipedi\u0430.org/")]
    [InlineData("wikipedia..org")]
    [InlineData("wikipedia.org.")]
    [InlineData("www.ro")]
    [InlineData("my_shop.ro")]
    [InlineData("ana@shop.ro")]
    [InlineData("https://ana:pw@shop.ro/")]
    [InlineData("https://shop.ro@evil.com/")]
    [InlineData("https://evil.com\\@shop.ro/")]
    [InlineData("shop.ro:8080")]
    [InlineData("https://shop.ro:443/a")]
    [InlineData("192.168.0.1:8080")]
    [InlineData("1.2.3.4")]
    [InlineData("localhost:5000")]
    [InlineData("ftp://shop.ro")]
    [InlineData("file:///C:/a.html")]
    [InlineData("shop.ro and emag.ro")]
    [InlineData("shop.ro/a\nb")]
    public void Only_a_plain_address_is_a_site(string? address) => TestSite.Read(address).ShouldBeNull();

    // A search engine puts what was searched for in the title, before its own name.
    [Theory]
    [InlineData("https://www.wikipedia.org - Google Search - Brave", SiteMatch.Unknown)]
    [InlineData("wikipedia.org - C\u0103utare Google - Google Chrome", SiteMatch.Unknown)]
    [InlineData("www.wikipedia.org at DuckDuckGo", SiteMatch.Unknown)]
    [InlineData("wikipedia.org - Google Chrome", SiteMatch.Yes)]
    [InlineData("wikipedia.org - Wikipedia, the free encyclopedia", SiteMatch.Yes)]
    [InlineData("Wikipedia, the free encyclopedia - Google Chrome", SiteMatch.Yes)]
    public void A_title_that_starts_with_the_address_can_be_a_search_for_it(string title, SiteMatch match) =>
        new TestSite("wikipedia.org").Match(new PlaceNow(null, title, FromPage: false)).ShouldBe(match);

    [Fact]
    public void A_site_is_at_most_253_characters()
    {
        var labels = string.Concat(Enumerable.Repeat(new string('a', 49) + ".", 5));

        TestSite.Read(labels + "ro").ShouldNotBeNull();
        TestSite.Read(labels + "abcd").ShouldBeNull();
    }

    [Theory]
    [InlineData("wikipedia.org", "wikipedia.org", SiteMatch.Yes)]
    [InlineData("wikipedia.org", "en.wikipedia.org", SiteMatch.Yes)]
    [InlineData("en.wikipedia.org", "wikipedia.org", SiteMatch.Yes)]
    [InlineData("en.wikipedia.org", "ro.wikipedia.org", SiteMatch.Yes)]
    [InlineData("bbc.co.uk", "itv.co.uk", SiteMatch.No)]
    [InlineData("a.com.au", "b.com.au", SiteMatch.No)]
    [InlineData("wikipedia.org", "google.com", SiteMatch.No)]
    [InlineData("wikipedia.org", "notwikipedia.org", SiteMatch.No)]
    [InlineData("google.com", "example.com", SiteMatch.No)]
    [InlineData("192.168.0.1", "192.168.0.1", SiteMatch.Yes)]
    [InlineData("192.168.0.1", "10.168.0.1", SiteMatch.No)]
    [InlineData("192.168.0.1", "[::1]", SiteMatch.No)]
    public void A_place_is_on_the_site(string site, string host, SiteMatch match) =>
        new TestSite(site).Match(new PlaceNow(host, "Cat", FromPage: true)).ShouldBe(match);

    [Theory]
    [InlineData("en.wikipedia.org", "Cat - Wikipedia", SiteMatch.Yes)]
    [InlineData("bbc.co.uk", "BBC News", SiteMatch.Yes)]
    [InlineData("wikipedia.org", "Wikipedians - Google Search", SiteMatch.Unknown)]
    [InlineData("wikipedia.org", "New Tab", SiteMatch.Unknown)]
    [InlineData("abc.info", "Contact info", SiteMatch.Unknown)]
    [InlineData("abc.info", "News from ABC today", SiteMatch.Yes)]
    [InlineData("192.168.0.1", "192 results", SiteMatch.Unknown)]
    [InlineData("google.com", "New Tab - Google Chrome", SiteMatch.Unknown)]
    [InlineData("google.com", "cats - Google Search - Google Chrome", SiteMatch.Yes)]
    [InlineData("microsoft.com", "New tab - Personal - Microsoft\u200b Edge", SiteMatch.Unknown)]
    [InlineData("brave.com", "New Tab - Brave", SiteMatch.Unknown)]
    public void Without_an_address_the_title_counts(string site, string title, SiteMatch match) =>
        new TestSite(site).Match(new PlaceNow(null, title, FromPage: false)).ShouldBe(match);

    // Some sites open at another address, and then name themselves at the end of the title.
    [Theory]
    [InlineData("gmail.com", "mail.google.com", "Inbox (3) - ana@gmail.com - Gmail - Google Chrome", SiteMatch.Yes)]
    [InlineData("gmail.com", "mail.google.com", "Inbox - ana@gmail.com - Gmail - Personal - Microsoft\u200b Edge", SiteMatch.Yes)]
    [InlineData("outlook.com", "outlook.live.com", "Mail - Ana - Outlook - Google Chrome", SiteMatch.Yes)]
    [InlineData("gmail.com", "mail.google.com", "Inbox | GMAIL", SiteMatch.Yes)]
    [InlineData("gmail.com", "mail.google.com", "Inbox \u2013 Gmail", SiteMatch.Yes)]
    [InlineData("gmail.com", "mail.google.com", "Inbox \u2014 Gmail \u2014 Mozilla Firefox", SiteMatch.Yes)]
    [InlineData("gmail.com", "mail.google.com", "Gmail", SiteMatch.Yes)]
    [InlineData("gmail.com", "accounts.google.com", "Gmail - Sign in", SiteMatch.No)]
    [InlineData("wikipedia.org", "google.com", "wikipedia - Google Search - Google Chrome", SiteMatch.No)]
    [InlineData("wikipedia.org", "news.example.com", "News about Wikipedia", SiteMatch.No)]
    [InlineData("google.com", "example.com", "Cats - Google Chrome", SiteMatch.No)]
    [InlineData("192.168.0.1", "example.com", "Router - 192", SiteMatch.No)]
    public void At_another_address_only_the_end_of_the_title_names_the_site(string site, string host, string title, SiteMatch match) =>
        new TestSite(site).Match(new PlaceNow(host, title, FromPage: true)).ShouldBe(match);

    // Chrome and Edge show their errors and their warnings at the same address. Only an error has the site's address for its title.
    [Theory]
    [InlineData("wikipedia.org - Google Chrome", SiteMatch.No)]
    [InlineData("wikipedia.org", SiteMatch.No)]
    [InlineData("example.com/a - Personal - Microsoft\u200b Edge", SiteMatch.No)]
    [InlineData("example.com is not available - Google Chrome", SiteMatch.No)]
    [InlineData("localhost - Google Chrome", SiteMatch.No)]
    [InlineData("192.168.0.1 - Google Chrome", SiteMatch.No)]
    [InlineData("Privacy error - Google Chrome", SiteMatch.Unknown)]
    [InlineData("Eroare de confiden\u021bialitate - Google Chrome", SiteMatch.Unknown)]
    [InlineData("Security error - Wikipedia", SiteMatch.Unknown)]
    [InlineData("Google Chrome", SiteMatch.Unknown)]
    public void An_error_page_is_another_place_and_a_warning_may_be_the_site(string title, SiteMatch match) =>
        new TestSite("wikipedia.org").Match(new PlaceNow("chromewebdata", title, FromPage: true)).ShouldBe(match);

    // One or two letters are in many titles, so there they have to stand by themselves.
    [Theory]
    [InlineData("x.com", "X", SiteMatch.Yes)]
    [InlineData("x.com", "Home / X", SiteMatch.Yes)]
    [InlineData("x.com", "x - Home", SiteMatch.Yes)]
    [InlineData("x.com", "Home | X", SiteMatch.Yes)]
    [InlineData("x.com", "Home \u2013 X", SiteMatch.Yes)]
    [InlineData("x.com", "X \u2014 Home", SiteMatch.Yes)]
    [InlineData("x.com", "Home / X - Google Chrome", SiteMatch.Yes)]
    [InlineData("x.com", "Mac OS X", SiteMatch.Unknown)]
    [InlineData("x.com", "X marks the spot", SiteMatch.Unknown)]
    [InlineData("x.com", "Home-X", SiteMatch.Unknown)]
    [InlineData("x.com", "Shop.com", SiteMatch.Unknown)]
    [InlineData("hp.com", "Laptops - HP", SiteMatch.Yes)]
    [InlineData("hp.com", "The best HP laptops", SiteMatch.Unknown)]
    public void A_short_name_in_a_title_has_to_stand_by_itself(string site, string title, SiteMatch match) =>
        new TestSite(site).Match(new PlaceNow(null, title, FromPage: false)).ShouldBe(match);
}
