using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public class PlaceNowTests
{
    [Fact]
    public void The_pages_own_address_counts_first()
    {
        var place = Browser(
            Element(1, "Edit", 40, "emag.ro"),
            Element(2, "Document", 100, "https://en.wikipedia.org/wiki/Cat", height: 700));

        place.ShouldBe(new PlaceNow("en.wikipedia.org", "Cat", FromPage: true));
        place.Shown.ShouldBe("en.wikipedia.org");
    }

    [Theory]
    [InlineData("about:blank")]
    [InlineData("file:///C:/a.html")]
    [InlineData("data:text/html,<p>a b</p>")]
    public void A_frame_doesnt_give_the_site_of_a_page_without_one(string address) =>
        Browser(
            Element(1, "Edit", 40, "emag.ro"),
            Element(2, "Document", 100, address, height: 700),
            Element(3, "Document", 200, "https://ads.example.com/a", height: 100))
            .ShouldBe(new PlaceNow(null, "Cat", FromPage: true));

    // A frame can be listed before its page: it is still the one inside.
    [Fact]
    public void The_outer_page_counts_not_a_frame_in_it() =>
        Browser(
            Element(1, "Document", 100, "https://ads.example.com/a", height: 100),
            Element(2, "Document", 100, "https://en.wikipedia.org/wiki/Cat", height: 700))
            .Host.ShouldBe("en.wikipedia.org");

    // macOS: the page has no address of its own, so a frame's address isn't taken for it.
    [Fact]
    public void A_frame_in_a_page_without_an_address_doesnt_count() =>
        Browser(
            Element(1, "Edit", 40, "ro.wikipedia.org"),
            Element(2, "WebArea", 100, null, height: 700),
            Element(3, "WebArea", 200, "https://ads.example.com/a", height: 100))
            .ShouldBe(new PlaceNow("ro.wikipedia.org", "Cat", FromPage: false));

    // macOS: the page has no address of its own.
    [Fact]
    public void The_address_bar_counts_when_the_page_has_none() =>
        Browser(Element(1, "Edit", 40, "ro.wikipedia.org"), Element(2, "WebArea", 100, null, height: 700))
            .ShouldBe(new PlaceNow("ro.wikipedia.org", "Cat", FromPage: false));

    [Theory]
    [InlineData("Document")]
    [InlineData("WebArea")]
    public void An_address_in_a_field_on_the_page_doesnt_count(string page) =>
        Browser(Element(1, page, 100, null, height: 700), Element(2, "Edit", 120, "emag.ro")).Host.ShouldBeNull();

    [Fact]
    public void A_line_on_the_page_isnt_the_address_bar() =>
        Browser(Element(1, "Document", 100, null, height: 700), Line(TextLines.Role, 120, "emag.ro") with { Id = 2 }).Host.ShouldBeNull();

    // A Mac's reading doesn't list the page itself, so only its height tells a field on the page from the address bar.
    [Fact]
    public void A_field_lower_in_the_window_isnt_the_address_bar() =>
        Browser(Element(1, "Edit", 500, "emag.ro")).Host.ShouldBeNull();

    [Theory]
    [InlineData(40, "en.wikipedia.org")]
    [InlineData(500, null)]
    public void On_a_picture_the_address_is_read_at_the_top(int y, string? host)
    {
        Browser(Line(TextLines.Role, y, "en.wikipedia.org")).Host.ShouldBe(host);
        Browser(Line(VisionRoles.ReadText, y, "en.wikipedia.org")).Host.ShouldBe(host);
    }

    [Fact]
    public void Two_addresses_at_the_top_of_a_picture_leave_the_site_unknown() =>
        Browser(Line(VisionRoles.ReadText, 10, "Node.js"), Line(VisionRoles.ReadText, 40, "emag.ro")).Host.ShouldBeNull();

    // OCR reads the icon at the start of the bar as a letter or a sign. A tab has its icon there too, so only an address with something after the site counts.
    [Theory]
    [InlineData("® localhost:8252/other", "localhost")]
    [InlineData("© en.wikipedia.org/wiki/Cat", "en.wikipedia.org")]
    [InlineData("25 emag.ro/a", "emag.ro")]
    [InlineData("< > CG — @ emag.ro/a", "emag.ro")]
    [InlineData("Not secure 10.0.0.5:8080/login", "10.0.0.5")]
    [InlineData("A Nesecurizat emag.ro/a", "emag.ro")]
    [InlineData("@ Node.js", null)]
    [InlineData("see emag.ro/a", null)]
    [InlineData("® emag.ro/a and more", null)]
    public void The_icon_before_the_address_doesnt_hide_it(string line, string? host) =>
        Browser(Line(VisionRoles.ReadText, 40, line)).Host.ShouldBe(host);

    // Google's own search box is so high on its page of results that it looks like the bar.
    [Fact]
    public void A_site_that_is_only_searched_for_isnt_the_open_one() =>
        Browser(Line(VisionRoles.ReadText, 40, "E; google.com/search?q=https%3A%2F%2Fwww.wikipedia.org&sca_esv"), Line(VisionRoles.ReadText, 110, "https://www.wikipedia.org")).Host.ShouldBeNull();

    // One misread letter in a line makes another site of it; what a field says is what the browser says.
    [Fact]
    public void An_address_read_off_a_picture_says_so()
    {
        Browser(Line(TextLines.Role, 40, "en.wikipedla.org")).FromPicture.ShouldBeTrue();
        Browser(Line(VisionRoles.ReadText, 40, "invoice.pdf")).FromPicture.ShouldBeTrue();
        Browser(Element(1, "Edit", 40, "emag.ro") with { Source = ElementSource.Vision }).FromPicture.ShouldBeTrue();

        Browser(Element(1, "Edit", 40, "emag.ro")).FromPicture.ShouldBeFalse();
        Browser(Element(1, "Document", 100, "https://emag.ro/", height: 700)).FromPicture.ShouldBeFalse();
        Browser().FromPicture.ShouldBeFalse();
    }

    [Theory]
    [InlineData("emag.ro:8080", "emag.ro")]
    [InlineData("localhost:5000", "localhost")]
    [InlineData("HTTPS://emag.ro/a", "emag.ro")]
    public void An_address_with_a_port_or_without_its_start_is_a_site(string address, string host) =>
        Browser(Element(1, "Edit", 40, address)).Host.ShouldBe(host);

    [Fact]
    public void A_window_left_of_the_main_screen_is_counted_from_its_own_corner()
    {
        var window = new UiElement(0, "Window", "Cat", new ScreenRect(-1920, -200, 1200, 800), true, "window");
        var line = Line(TextLines.Role, -160, "emag.ro") with { Bounds = new ScreenRect(-1800, -160, 200, 20) };

        PlaceNow.Of(new ScreenState("Cat", [window, line], default, []), isBrowser: true).Host.ShouldBe("emag.ro");
    }

    // Chrome and Edge give their own error page this address.
    [Fact]
    public void A_browsers_error_page_shows_the_title() =>
        Browser(Element(2, "Document", 100, "chrome-error://chromewebdata/", height: 700)).Shown.ShouldBe("Cat");

    // A server or an extension isn't a site.
    [Theory]
    [InlineData("file://server/a.html")]
    [InlineData("chrome-extension://abcdef/a.html")]
    [InlineData("safari-web-extension://abcdef/a.html")]
    [InlineData("devtools://devtools/bundled/devtools_app.html")]
    [InlineData("chrome://settings/")]
    [InlineData("ftp://shop.ro/a")]
    public void Only_a_site_is_a_host(string address)
    {
        Browser(Element(1, "Document", 100, address, height: 700)).ShouldBe(new PlaceNow(null, "Cat", FromPage: true));
        Browser(Element(1, "Edit", 40, address)).Host.ShouldBeNull();
    }

    [Fact]
    public void Another_app_shows_its_title()
    {
        var window = new UiElement(0, "Window", "Untitled - Notepad", new ScreenRect(0, 0, 1200, 800), true, "window");
        var screen = new ScreenState("Untitled - Notepad", [window, Element(1, "Document", 40, "https://emag.ro")], default, []);

        var place = PlaceNow.Of(screen, isBrowser: false);

        place.ShouldBe(new PlaceNow(null, "Untitled - Notepad", FromPage: false));
        place.Shown.ShouldBe("Untitled - Notepad");
    }

    [Theory]
    [InlineData("about:blank", "about:blank", "an empty page")]
    [InlineData("chrome://newtab/", "chrome://newtab/", "an empty page")]
    [InlineData("chrome://settings/", "chrome://settings/", "Cat")]
    [InlineData("chrome://newtab/", "chrome://settings/", null)]
    [InlineData("chrome://newtab/", null, null)]
    [InlineData(null, null, null)]
    [InlineData("https://emag.ro/", "https://emag.ro/", null)]
    [InlineData("file:///C:/a.html", "file:///C:/a.html", null)]
    public void The_same_page_of_the_browsers_own_is_told_in_words(string? before, string? after, string? shown)
    {
        static ScreenState Page(string? address) => Screen([Element(1, "Edit", 40, ""), Element(2, "Document", 100, address, height: 700)]);

        PlaceNow.SameOwnPage(Page(before), Page(after)).ShouldBe(shown);
    }

    // Without the page nothing says whose page it is, whatever the address bar shows.
    [Fact]
    public void A_page_that_isnt_listed_is_not_known_as_the_browsers_own()
    {
        var screen = Screen([Element(1, "Edit", 40, "chrome://newtab/")]);

        PlaceNow.SameOwnPage(screen, screen).ShouldBeNull();
    }

    [Fact]
    public void The_only_field_above_the_page_is_the_address_bar() =>
        AddressBar(Element(1, "Edit", 40, ""), Element(2, "Document", 100, "https://emag.ro/", height: 700), Element(3, "Edit", 120, "emag.ro")).ShouldBe(1);

    [Theory]
    [InlineData("", "emag.ro", 2)]
    [InlineData("cats", "https://emag.ro/a", 2)]
    [InlineData("about:blank", "cats", 1)]
    [InlineData("localhost:5000/a", "", 1)]
    [InlineData("", "cats", null)]
    [InlineData("emag.ro", "shop.ro", null)]
    public void Of_more_fields_only_one_with_an_address_is_the_address_bar(string first, string second, int? bar) =>
        AddressBar(Element(1, "Edit", 20, first), Element(2, "Edit", 60, second)).ShouldBe(bar);

    // On a Mac the page isn't listed, so the only field at the top can be the page's own search box.
    [Theory]
    [InlineData("emag.ro", 1)]
    [InlineData("https://emag.ro/a", 1)]
    [InlineData("about:blank", 1)]
    [InlineData("cats", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Without_the_page_only_a_field_with_an_address_is_the_address_bar(string? text, int? bar) =>
        AddressBar(Element(1, "Edit", 40, text)).ShouldBe(bar);

    [Fact]
    public void Without_a_field_at_the_top_there_is_no_address_bar()
    {
        AddressBar(Element(1, "Edit", 500, "emag.ro")).ShouldBeNull();
        AddressBar(Element(1, "Button", 40, "emag.ro")).ShouldBeNull();
        AddressBar(Line(VisionRoles.ReadText, 40, "emag.ro")).ShouldBeNull();
        PlaceNow.AddressBar(new ScreenState("Cat", [], default, [])).ShouldBeNull();
    }

    private static int? AddressBar(params UiElement[] elements) => PlaceNow.AddressBar(Screen(elements))?.Id;

    private static PlaceNow Browser(params UiElement[] elements) => PlaceNow.Of(Screen(elements), isBrowser: true);

    private static ScreenState Screen(UiElement[] elements) =>
        new("Cat", [new UiElement(0, "Window", "Cat", new ScreenRect(0, 0, 1200, 800), true, "window"), .. elements], default, []);

    private static UiElement Element(int id, string role, int y, string? value, int height = 20) =>
        new(id, role, "", new ScreenRect(100, y, 600, height), true, $"{role}:{id}", value);

    private static UiElement Line(string role, int y, string text) =>
        new(1, role, text, new ScreenRect(100, y, 200, 20), true, $"{role}:{text}", text, ElementSource.Vision);
}
