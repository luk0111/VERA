using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>Which site or window a reading shows. A wrong site is worse than none, so <see cref="Host"/> is null when it isn't clear.</summary>
/// <param name="Host">The open site in a browser, e.g. <c>en.wikipedia.org</c>; null in another app, or when it can't be read.</param>
/// <param name="Title">The window's title.</param>
/// <param name="FromPage">Whether the page itself said its address.</param>
public sealed record PlaceNow(string? Host, string Title, bool FromPage)
{
    /// <summary>The site, or the window's title when there is none.</summary>
    public string Shown => Host ?? Title;

    /// <summary>Where the reading is. Only a browser has a site.</summary>
    /// <param name="screen">A reading, with the window as its first element.</param>
    /// <param name="isBrowser">Whether the app is a browser.</param>
    public static PlaceNow Of(ScreenState screen, bool isBrowser)
    {
        ArgumentNullException.ThrowIfNull(screen);
        if (!isBrowser || screen.Elements is not [{ Id: 0, Bounds: var window }, ..])
        {
            return new(null, screen.WindowTitle, FromPage: false);
        }

        var pages = screen.Elements.Where(e => e.Id >= 1 && e.Role is "Document" or "WebArea").ToList();
        // A frame is a page too, inside the one that counts and smaller than it.
        var address = pages.MaxBy(p => (long)p.Bounds.Width * p.Bounds.Height)?.Value;
        var page = PageAddresses.HostOf(address);
        if (page is not null || NamesNoSite(address))
        {
            return new(page, screen.WindowTitle, FromPage: true);
        }

        // A Mac's reading doesn't list the page itself, so the height also keeps the page's own fields out.
        var bar = screen.Elements
            .Where(e => e.Id >= 1 && e.Role == "Edit" && IsAtTop(e.Bounds, window) && !pages.Any(p => Holds(p.Bounds, e.Bounds)))
            .Select(e => PageAddresses.HostOf(e.Value))
            .FirstOrDefault(h => h is not null);
        return new(bar ?? ReadAtTop(screen.Elements, window), screen.WindowTitle, FromPage: false);
    }

    // An address such as about:blank or a file's: the site of a frame or of the address bar isn't this page's.
    private static bool NamesNoSite(string? address) =>
        PageAddresses.Matches(address) || address?.StartsWith("data:", StringComparison.OrdinalIgnoreCase) == true;

    // In a picture the address bar is a line of text like any other: two sites up there, as in a tab and a bookmark, leave it unknown.
    private static string? ReadAtTop(IReadOnlyList<UiElement> elements, ScreenRect window)
    {
        var hosts = elements
            .Where(e => e.Id >= 1 && (TextLines.Is(e) || (e.Source == ElementSource.Vision && e.Role == VisionRoles.ReadText))
                && IsAtTop(e.Bounds, window))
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
}
