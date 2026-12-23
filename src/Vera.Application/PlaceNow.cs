using System.Text.RegularExpressions;
using Vera.Core;
using Vera.Knowledge;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>Which site or window a reading shows. A wrong site is worse than none, so <see cref="Host"/> is null when it isn't clear.</summary>
/// <param name="Host">The open site in a browser, e.g. <c>en.wikipedia.org</c>; null in another app, or when it can't be read.</param>
/// <param name="Title">The window's title.</param>
/// <param name="FromPage">Whether the page itself said its address.</param>
public sealed partial record PlaceNow(string? Host, string Title, bool FromPage)
{
    /// <summary>Whether <see cref="Host"/> was read off a picture: one misread letter makes another site of it, and a bookmark or a file's name can look like one.</summary>
    public bool FromPicture { get; init; }

    /// <summary>The site, or the window's title when there is none.</summary>
    public string Shown => Host is null || IsErrorPage ? Title : Host;

    /// <summary>Whether the browser shows a page of its own instead of the site, an error or a warning: Chrome and Edge give both this site.</summary>
    internal bool IsErrorPage => Host == "chromewebdata";

    /// <summary>
    /// Whether that page says that a site couldn't be opened, and not a warning the tester may want to click through: only an error has the site's address
    /// for its title, or at its start.
    /// </summary>
    internal bool CouldntOpen =>
        IsErrorPage && UiKnowledge.Default.WithoutBrowser(Title).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is [var first, ..]
        && (PageAddresses.HostOf(first) is not null || Uri.CheckHostName(first) is UriHostNameType.IPv4 or UriHostNameType.IPv6);

    /// <summary>Where the reading is. Only a browser has a site.</summary>
    /// <param name="screen">A reading, with the window as its first element.</param>
    /// <param name="isBrowser">Whether the app is a browser.</param>
    public static PlaceNow Of(ScreenState screen, bool isBrowser)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (!isBrowser || screen.Elements is not [{ Id: 0 }, ..])
        {
            return new(null, screen.WindowTitle, FromPage: false);
        }

        var address = PageAddress(screen);
        var page = SiteOf(address);
        if (page is not null || NamesNoSite(address))
        {
            return new(page, screen.WindowTitle, FromPage: true);
        }

        var (host, fromPicture, _) = ReadBar(screen);
        return new(host, screen.WindowTitle, FromPage: false) { FromPicture = fromPicture };
    }

    /// <summary>
    /// What a browser shows when that clearly isn't the site, in words for the tester, e.g. <c>google.com</c> or <c>an empty page</c>; null when it is the site,
    /// or when nobody can tell.
    /// </summary>
    internal static string? OtherThan(TestSite site, ScreenState screen)
    {
        ArgumentNullException.ThrowIfNull(site);
        var place = Of(screen, isBrowser: true);
        return OwnPageShown(screen) ?? (site.Match(place) != SiteMatch.No ? null
            : place.IsErrorPage ? "an error page"
            : place.Host);
    }

    /// <summary>
    /// The same as <see cref="OtherThan"/>, but null too when the site was read off a picture: one misread letter is too little to leave a page, or to tell
    /// the tester where VERA is.
    /// </summary>
    internal static string? SurelyOtherThan(TestSite site, ScreenState screen) => Of(screen, isBrowser: true).FromPicture ? null : OtherThan(site, screen);

    /// <summary>
    /// The page of the browser's own that both readings show, in the words of <see cref="OtherThan"/>; null when it is another page or a site's, or when the
    /// page doesn't say its address.
    /// </summary>
    internal static string? SameOwnPage(ScreenState before, ScreenState after) => PageAddress(before) == PageAddress(after) ? OwnPageShown(after) : null;

    // A page of the browser's own, such as a new tab or its settings, in words for the tester; null on any other.
    private static string? OwnPageShown(ScreenState screen)
    {
        var address = PageAddress(screen) ?? "";
        return EmptyPage().IsMatch(address) ? "an empty page"
            : !OwnPage().IsMatch(address) ? null
            : UiKnowledge.Default.WithoutBrowser(screen.WindowTitle).Trim() is { Length: > 0 } title ? title
            : "a page of its own";
    }

    /// <summary>
    /// Whether the browser shows an empty tab, where nothing can be lost: the page's address says so, or its title when the page doesn't say its address,
    /// as on a picture.
    /// </summary>
    internal static bool IsEmptyPage(ScreenState screen) =>
        PageAddress(screen) is { Length: > 0 } address ? EmptyPage().IsMatch(address) : EmptyTitle().IsMatch(UiKnowledge.Default.WithoutBrowser(screen.WindowTitle).Trim());

    /// <summary>Whether a new tab was opened between these two readings: the tab is empty, or at least it shows another page.</summary>
    internal static bool IsNewTab(ScreenState before, ScreenState after) =>
        IsEmptyPage(after) || (before.WindowTitle != after.WindowTitle && (PageAddress(after) is not { Length: > 0 } address || address != PageAddress(before)));

    /// <summary>
    /// Whether this text can be read above the page, where the address bar is. Text read off a picture may have a few wrong letters, and the end of a long text
    /// may be cut off.
    /// </summary>
    internal static bool IsTypedAtTop(ScreenState screen, string text)
    {
        var typed = Plain(text);
        return typed.Length == 0 || (TestSite.Typed(text) is { } site && InBar(screen) == site.Host) || AboveThePage(screen).Any(e =>
            e.Source == ElementSource.Vision || TextLines.Is(e) ? IsAlike(Plain(e.Value ?? e.Name), typed)
            : e.Role == "Edit" && Plain(e.Value ?? "").Contains(typed, StringComparison.Ordinal));
    }

    // Without what a browser may leave out or add: https://, spaces and signs.
    private static string Plain(string text) =>
        string.Concat(Protocol().Replace(text.Trim(), "").Where(char.IsLetterOrDigit)).ToLowerInvariant();

    // Enough of a long text to tell it from other lines, when the bar only shows a part.
    private const int LongEnough = 12;

    private static bool IsAlike(string read, string typed) =>
        Misread.IsIn(read, typed) || (read.Length >= LongEnough && read.Length < typed.Length && Misread.IsIn(typed, read));

    /// <summary>The site in a browser's address bar, open or only typed; null when it can't be read.</summary>
    internal static string? InBar(ScreenState screen) => ReadBar(screen).Host;

    /// <summary>The field or line above the page that shows a site; null when none does, or when it isn't clear which one is the address bar.</summary>
    internal static UiElement? BarWithSite(ScreenState screen) => ReadBar(screen).Bar;

    private static (string? Host, bool FromPicture, UiElement? Bar) ReadBar(ScreenState screen)
    {
        var atTop = AboveThePage(screen);
        foreach (var field in atTop.Where(e => e.Role == "Edit"))
        {
            if (SiteOf(field.Value) is { } host)
            {
                return (host, field.Source == ElementSource.Vision, field);
            }
        }

        var (read, line) = ReadLines(atTop);
        return (read, read is not null, line);
    }

    /// <summary>
    /// The address bar itself, when only one field can be it: the only one above the page, or the only one there with an address in it. Null when it isn't clear.
    /// When the page isn't listed, as on a Mac, only an address tells it from the page's own search box.
    /// </summary>
    internal static UiElement? AddressBar(ScreenState screen)
    {
        var fields = AboveThePage(screen).Where(e => e.Role == "Edit").ToList();
        return fields is [var only] && Pages(screen).Count > 0 ? only
            : fields.Where(f => PageAddresses.Matches(f.Value?.Trim()) || PageAddresses.HostOf(f.Value) is not null).ToList() is [var bar] ? bar
            : null;
    }

    /// <summary>
    /// Tells which elements of a browser's reading are on the page, and not in the browser's own bar: by the page's place, or by height when the page isn't
    /// listed, as on a Mac or a picture. Without a window everything is.
    /// </summary>
    internal static Func<UiElement, bool> OnPage(ScreenState screen)
    {
        if (screen.Elements is not [{ Id: 0, Bounds: var window }, ..])
        {
            return _ => true;
        }

        var pages = Pages(screen);
        return pages.Count > 0 ? e => pages.Any(p => Holds(p.Bounds, e.Bounds)) : e => !IsAtTop(e.Bounds, window);
    }

    // Where a browser has its own bar. A Mac's reading doesn't list the page itself, so the height also keeps the page's own fields and lines out.
    private static List<UiElement> AboveThePage(ScreenState screen)
    {
        if (screen.Elements is not [{ Id: 0, Bounds: var window }, ..])
        {
            return [];
        }

        var pages = Pages(screen);
        return [.. screen.Elements.Where(e => e.Id >= 1 && IsAtTop(e.Bounds, window) && !pages.Any(p => Holds(p.Bounds, e.Bounds)))];
    }

    /// <summary>Whether nothing of the page is listed yet, only the page itself: its address can be there before the rest.</summary>
    internal static bool IsPageEmpty(ScreenState screen)
    {
        var onPage = OnPage(screen);
        return !screen.Elements.Any(e => e.Id >= 1 && !IsPage(e) && onPage(e));
    }

    /// <summary>What the page says its address is; null when it doesn't.</summary>
    // A frame is a page too, inside the one that counts and smaller than it.
    internal static string? PageAddress(ScreenState screen) => Pages(screen).MaxBy(p => (long)p.Bounds.Width * p.Bounds.Height)?.Value?.Trim();

    // The computer a file is on, an extension's number or the name of a browser's own page is no site.
    private static string? SiteOf(string? address) => address is not null && NoSite().IsMatch(address) ? null : PageAddresses.HostOf(address);

    private static List<UiElement> Pages(ScreenState screen) => [.. screen.Elements.Where(e => e.Id >= 1 && IsPage(e))];

    private static bool IsPage(UiElement element) => element.Role is "Document" or "WebArea";

    // An address such as about:blank or a file's: the site of a frame or of the address bar isn't this page's.
    private static bool NamesNoSite(string? address) =>
        PageAddresses.Matches(address) || address?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true;

    // In a picture the address bar is a line of text like any other: two sites up there, as in a tab and a bookmark, leave it unknown.
    private static (string? Host, UiElement? Line) ReadLines(IEnumerable<UiElement> atTop)
    {
        var sites = atTop
            .Where(e => TextLines.Is(e) || (e.Source == ElementSource.Vision && e.Role == VisionRoles.ReadText))
            .Select(e => (Host: SiteOf(BeforeAddress().Replace(e.Name.Trim(), "")), Line: e))
            .Where(s => s.Host is not null)
            .DistinctBy(s => s.Host)
            .ToList();
        return sites is [var only] ? only : (null, null);
    }

    // Counted from the window, which can be anywhere, also left of the main monitor.
    private static bool IsAtTop(ScreenRect element, ScreenRect window) =>
        element.Y + (element.Height / 2.0) < window.Y + (window.Height / 5.0);

    private static bool Holds(ScreenRect r, ScreenRect element)
    {
        var (x, y) = (element.X + (element.Width / 2.0), element.Y + (element.Height / 2.0));
        return x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
    }

    // What OCR reads in front of the address, on the same line: the icon there and the buttons before it, as a sign or two each, and the browser's warning. A tab has an icon before its title
    // too, and a title such as "Node.js" looks like a site, so only an address with something after the site counts.
    [GeneratedRegex(@"^(?:\S{1,2}\s+)*(?:(?:not secure|nesecurizat)\s+)?(?=\S+[:/?#]\S*$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BeforeAddress();

    // chrome-error is IsErrorPage.
    [GeneratedRegex(@"^\s*(?!https?:|chrome-error:)[a-z][a-z0-9+.-]*://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoSite();

    // There is nothing to lose on such a page. Firefox's about:reader shows a page of a site.
    [GeneratedRegex(@"^(?:about(?!:reader)|chrome|chrome-search|edge|brave|opera|vivaldi|arc):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OwnPage();

    [GeneratedRegex(@"^(?:about:(?:blank|newtab|home)(?![\w-])|(?:chrome|chrome-search|edge|brave|opera|vivaldi|arc)://(?:new-?tab|startpage|local-ntp))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmptyPage();

    // A new tab's title, in the languages of the browsers VERA is most likely to meet; Firefox shows only its own name. Edge adds "and 2 more pages".
    [GeneratedRegex(@"^(?:|new (?:private )?tab|start ?page|speed dial|filă nouă|neuer tab|nouvel onglet|nueva pestaña|nuova scheda|nova guia|novo separador|nieuw tabblad|nowa karta|új lap)(?: (?:and|și) \d+ .+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmptyTitle();

    [GeneratedRegex(@"^https?://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Protocol();
}
