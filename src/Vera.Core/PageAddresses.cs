using System.Text.RegularExpressions;

namespace Vera.Core;

/// <summary>Recognises the address of a web page, which a browser gives as the page's value.</summary>
public static partial class PageAddresses
{
    public static bool Matches(string? value) => value is not null && Address().IsMatch(value);

    /// <summary>
    /// The site an address is on, in lower case and without <c>www.</c>; null when the text isn't an address or names no site.
    /// An address bar leaves out <c>https://</c>, so an address without it counts too: a name with a dot that ends in letters, <c>localhost</c>,
    /// or an IP address with a port or a path, as on its own it may be a version number.
    /// </summary>
    public static string? HostOf(string? text)
    {
        var address = text?.Trim();
        if (address is null)
        {
            return null;
        }

        var host = Matches(address)
            ? Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Host : ""
            : Bare().Match(address).Groups["host"].Value;
        host = host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        return host.Length == 0 ? null : host;
    }

    /// <summary>The text with every full address in it cut to its site: the rest of an address can hold what somebody typed, or a key to their account.</summary>
    public static string CutToSites(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Inside().Replace(text, m => m.Groups["host"].Value is { Length: > 0 } host ? host : "an address");
    }

    // With a scheme anything is an address; without one, only a site, an IP address or localhost with something after it.
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}@./-])(?:[a-z][a-z0-9+.-]*://(?:[^\s/?#@""]*@)?(?<host>[^\s/?#""]*)(?:[/?#][^\s""]*)?|(?<host>(?:localhost|\d{1,3}(?:\.\d{1,3}){3}|(?:[\p{L}\p{N}-]+\.)+\p{L}{2,})(?::\d{1,5})?)(?:/[^\s""]*|[?#][^\s""]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Inside();

    [GeneratedRegex(
        @"^(?<host>(?:[\p{L}\p{N}-]+\.)+\p{L}{2,}|(?i:localhost)|\d{1,3}(?:\.\d{1,3}){3}(?=[:/?#]))(?::\d{1,5})?(?:[/?#]\S*)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Bare();

    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*://|about:)\S*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
