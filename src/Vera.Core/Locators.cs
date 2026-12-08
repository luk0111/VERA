using System.Text.RegularExpressions;

namespace Vera.Core;

/// <summary>
/// Locators of elements that would otherwise share one, e.g. two "OK" buttons: <c>Button:OK</c> and <c>Button:OK#2</c>, counted in reading order.
/// The count follows that order, so it changes when an element above appears or goes: to follow an element into a new reading,
/// compare locators without it (<see cref="WithoutCount"/>) and pick the nearest.
/// </summary>
public static partial class Locators
{
    /// <summary>The locator as it would be without other elements sharing it, e.g. <c>Button:OK</c> for <c>Button:OK#2</c>.</summary>
    public static string WithoutCount(string locator)
    {
        ArgumentNullException.ThrowIfNull(locator);
        return Count().Replace(locator, "");
    }

    /// <summary>The locator for the <paramref name="occurrence"/>-th element with it: the first keeps it, the second gets <c>#2</c>, and so on.</summary>
    public static string Counted(string locator, int occurrence) =>
        occurrence <= 1 ? locator : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{locator}#{occurrence}");

    [GeneratedRegex(@"#\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex Count();
}
