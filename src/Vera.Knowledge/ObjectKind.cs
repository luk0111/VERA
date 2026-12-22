namespace Vera.Knowledge;

/// <summary>A kind of object on the screen, such as a button or a text field, as its JSON file describes it.</summary>
/// <param name="Id">The kind's name, the same as its file's.</param>
/// <param name="Roles">The roles VERA lists such an object with; the first one is the usual.</param>
/// <param name="ModelWords">Other words a model may answer with instead of a role.</param>
/// <param name="TesterWords">The words a tester may call it in a step.</param>
/// <param name="Can">What can be done with it: click, type, scroll, drag.</param>
/// <param name="LooksLike">One line that says what it looks like.</param>
/// <param name="MinShare">The smallest part of the window it can cover (0.25 is a quarter); null when there is no limit.</param>
/// <param name="MaxShare">The largest part of the window it can cover; null when there is no limit.</param>
public sealed record ObjectKind(
    string Id, IReadOnlyList<string> Roles, IReadOnlyList<string> ModelWords, IReadOnlyList<string> TesterWords,
    IReadOnlyList<string> Can, string LooksLike, double? MinShare = null, double? MaxShare = null)
{
    /// <summary>The usual role.</summary>
    public string Role => Roles[0];

    /// <summary>Whether text can be typed into it.</summary>
    public bool TakesText => Can.Contains("type");
}
