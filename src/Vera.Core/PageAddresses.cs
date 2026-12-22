using System.Text.RegularExpressions;

namespace Vera.Core;

/// <summary>Recognises the address of a web page, which a browser gives as the page's value.</summary>
public static partial class PageAddresses
{
    public static bool Matches(string? value) => value is not null && Address().IsMatch(value);

    [GeneratedRegex(@"^(?:[a-z][a-z0-9+.-]*://|about:)\S*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
