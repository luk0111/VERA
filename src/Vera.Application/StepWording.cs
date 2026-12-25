using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Application;

/// <summary>
/// Puts a line of steps the way models often write it into the forms <see cref="StepParser"/> knows, only where it can mean just one thing.
/// Read as they are, some of these lines are refused, and others are worse: in <c>type "cats" into the search box and press enter</c> nothing would press enter.
/// </summary>
internal static partial class StepWording
{
    /// <summary>The actions on a line, in order: one for most lines, more for <c>click the search box, type "cats" and press enter</c>.</summary>
    public static IReadOnlyList<string> Actions(string line)
    {
        // A check is one step, whatever it is about.
        if (!StartsWithAction().IsMatch(line))
        {
            return [Checked(line)];
        }

        var actions = new List<string>();
        var from = 0;
        foreach (var cut in QuotedOrCut().Matches(line).Where(m => m.Groups["cut"].Success))
        {
            actions.Add(line[from..cut.Index]);
            from = cut.Index + cut.Length;
        }

        actions.Add(from == 0 ? line : line[from..].TrimEnd('.'));
        return [.. actions.Select(a => TypedIn().Replace(a, "${typed} into "))];
    }

    /// <summary>The line with where to type, when it only says what: models click a field and then type, and it goes there.</summary>
    /// <param name="before">The step before it; null when there is none.</param>
    public static string WithPlace(string line, StepCommand? before) =>
        before is ClickStep clicked && OnlyText().IsMatch(line) ? $"{line} into {clicked.Target}" : line;

    // "contains" is for text in quotes. "The page contains an image" is about a thing that is there.
    private static string Checked(string line) =>
        ContainsAThing().Match(line) is { Success: true } said ? $"expect {said.Groups["what"].Value} in {said.Groups["where"].Value}" : line;

    [GeneratedRegex(@"^(?:click|right[ -]click|double[ -]click|type|press|hover)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StartsWithAction();

    // Texts in quotes are passed over whole. Outside them a new action starts only before a text to type, or before a key that ends the line or is followed by another action.
    [GeneratedRegex(
        @"""(?:[^""\\]|\\.)*""|(?<cut>(?:[ \t]*,[ \t]*(?:and[ \t]+)?(?:then[ \t]+)?|[ \t]+and[ \t]+(?:then[ \t]+)?|[ \t]+then[ \t]+)(?=type[ \t]+""|press[ \t]+(?:the[ \t]+)?(?:enter|return|tab|esc|escape)(?:[ \t]+key)?[ \t]*(?:\.?$|,|and[ \t]|then[ \t])))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuotedOrCut();

    [GeneratedRegex(@"^(?<typed>type[ \t]+""(?:[^""\\]|\\.)*"")[ \t]+in[ \t]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypedIn();

    // type "cats", with nothing after the text.
    [GeneratedRegex(@"^type\s+""(?:[^""\\]|\\.)*""$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OnlyText();

    [GeneratedRegex(@"^expect[ \t]+(?:that[ \t]+)?(?<where>[^""]+?)[ \t]+contains[ \t]+(?<what>(?:(?:an?|some|at least one)[ \t]+[^""]+|(?:pictures|images|photos)\b[^""]*))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ContainsAThing();
}
