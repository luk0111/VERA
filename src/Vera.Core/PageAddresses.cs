using System.Text.RegularExpressions;

namespace Vera.Core;

/// <summary>Recognises the address of a web page, which a browser gives as the page's value.</summary>
public static partial class PageAddresses
{
    public static bool Matches(string? value) => value is not null && Address().IsMatch(value);

    /// <summary>
    /// The site an address is on, in lower case and without <c>www.</c>; null when the text isn't an address or names no site.
    /// An address bar leaves out <c>https://</c>, so an address without it counts too, when its name has a dot and ends in letters.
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

    [GeneratedRegex(@"^(?<host>(?:[\p{L}\p{N}-]+\.)+\p{L}{2,})(?::\d{1,5})?(?:[/?#]\S*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Bare();

    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*://|about:)\S*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
