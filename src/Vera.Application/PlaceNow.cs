using System.Text.RegularExpressions;
using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>Which site or window a reading shows. A wrong site is worse than none, so <see cref="Host"/> is null when it isn't clear.</summary>
/// <param name="Host">The open site in a browser, e.g. <c>en.wikipedia.org</c>; null in another app, or when it can't be read.</param>
/// <param name="Title">The window's title.</param>
/// <param name="FromPage">Whether the page itself said its address.</param>
public sealed partial record PlaceNow(string? Host, string Title, bool FromPage)
{
    /// <summary>The site, or the window's title when there is none.</summary>
    public string Shown => Host is null || IsErrorPage ? Title : Host;

    /// <summary>Whether the browser shows a page of its own instead of the site, an error or a warning: Chrome and Edge give both this site.</summary>
    internal bool IsErrorPage => Host == "chromewebdata";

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

        return new(InBar(screen), screen.WindowTitle, FromPage: false);
    }

    /// <summary>Whether the page itself says that it is one of the browser's own, such as a new tab or the settings: there is nothing on it to lose.</summary>
    internal static bool IsBrowsersOwn(ScreenState screen) => PageAddress(screen) is { } address && OwnPage().IsMatch(address);

    /// <summary>Whether that page is a new tab, or one with nothing on it.</summary>
    internal static bool IsEmptyPage(ScreenState screen) => PageAddress(screen) is { } address && EmptyPage().IsMatch(address);

    /// <summary>The site in a browser's address bar, open or only typed; null when it can't be read.</summary>
    internal static string? InBar(ScreenState screen)
    {
        if (screen.Elements is not [{ Id: 0, Bounds: var window }, ..])
        {
            return null;
        }

        // A Mac's reading doesn't list the page itself, so the height also keeps the page's own fields and lines out.
        var pages = Pages(screen);
        var atTop = screen.Elements.Where(e => e.Id >= 1 && IsAtTop(e.Bounds, window) && !pages.Any(p => Holds(p.Bounds, e.Bounds))).ToList();
        return atTop.Where(e => e.Role == "Edit").Select(e => SiteOf(e.Value)).FirstOrDefault(h => h is not null) ?? ReadLines(atTop);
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

    // What the page says its address is. A frame is a page too, inside the one that counts and smaller than it.
    private static string? PageAddress(ScreenState screen) => Pages(screen).MaxBy(p => (long)p.Bounds.Width * p.Bounds.Height)?.Value?.Trim();

    // The computer a file is on, or an extension's number, is no site.
    private static string? SiteOf(string? address) => address is not null && NoSite().IsMatch(address) ? null : PageAddresses.HostOf(address);

    private static List<UiElement> Pages(ScreenState screen) => [.. screen.Elements.Where(e => e.Id >= 1 && e.Role is "Document" or "WebArea")];

    // An address such as about:blank or a file's: the site of a frame or of the address bar isn't this page's.
    private static bool NamesNoSite(string? address) =>
        PageAddresses.Matches(address) || address?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true;

    // In a picture the address bar is a line of text like any other: two sites up there, as in a tab and a bookmark, leave it unknown.
    private static string? ReadLines(IEnumerable<UiElement> atTop)
    {
        var hosts = atTop
            .Where(e => TextLines.Is(e) || (e.Source == ElementSource.Vision && e.Role == VisionRoles.ReadText))
            .Select(e => PageAddresses.HostOf(e.Name))
            .OfType<string>()
            .Distinct()
            .ToList();
        return hosts is [var only] ? only : null;
    }

    // Counted from the window, which can be anywhere, also left of the main monitor.
    private static bool IsAtTop(ScreenRect element, ScreenRect window) =>
        element.Y + (element.Height / 2.0) < window.Y + (window.Height / 5.0);

    private static bool Holds(ScreenRect r, ScreenRect element)
    {
        var (x, y) = (element.X + (element.Width / 2.0), element.Y + (element.Height / 2.0));
        return x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
    }

    [GeneratedRegex(@"^\s*(?:file|[a-z]+-extension):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NoSite();

    // Not chrome-error: that one is IsErrorPage.
    [GeneratedRegex(@"^(?:about|chrome|chrome-search|edge|brave|opera|vivaldi|arc):", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OwnPage();

    [GeneratedRegex(@"^(?:about:|(?:chrome|chrome-search|edge|brave|opera|vivaldi|arc)://(?:new-?tab|startpage|local-ntp))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EmptyPage();
}
