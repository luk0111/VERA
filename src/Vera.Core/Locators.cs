using System.Globalization;

namespace Vera.Core;

/// <summary>
/// Locators of elements that would otherwise share one, e.g. two "OK" buttons: <c>Button:OK</c> and <c>Button:OK#2</c>, counted in reading order.
/// The count follows that order, so it changes when an element above appears or goes: to follow an element into a new reading,
/// compare locators without it (<see cref="WithoutCount"/>) and pick the nearest.
/// </summary>
public static class Locators
{
    /// <summary>
    /// The element's locator as it would be without other elements sharing it, e.g. <c>Button:OK</c> for the second OK, <c>Button:OK#2</c>.
    /// Only the count VERA added comes off (see <see cref="UiElement.Occurrence"/>), never a number in the name, as in <c>Hyperlink:Issue #42</c>.
    /// </summary>
    public static string WithoutCount(UiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var count = Count(element.Occurrence);
        return element.Occurrence > 1 && element.Locator.EndsWith(count, StringComparison.Ordinal) ? element.Locator[..^count.Length] : element.Locator;
    }

    /// <summary>The locator for the <paramref name="occurrence"/>-th element with it: the first keeps it, the second gets <c>#2</c>, and so on.</summary>
    public static string Counted(string locator, int occurrence) =>
        occurrence <= 1 ? locator : locator + Count(occurrence);

    private static string Count(int occurrence) => "#" + occurrence.ToString(CultureInfo.InvariantCulture);
}
