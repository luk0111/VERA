using System.Text.RegularExpressions;

namespace Vera.Application;

/// <summary>
/// Tells a short "find the search button" in the chat, which shows where it is, from a message for the model:
/// a test ("find the cat and click it", "find the cat, scroll if you have to"), a question, or a search for bugs or in a file.
/// </summary>
public static partial class ChatFind
{
    /// <returns>What to show, e.g. <c>the search button</c>; null when the message is for the model.</returns>
    public static string? Asked(string message)
    {
        ArgumentNullException.ThrowIfNull(message);

        // Find already saves and opens a screenshot with the element boxed: "and send me a screenshot" asks for nothing more.
        message = Screenshot().Replace(message, "");
        var find = Find().Match(message);
        return find.Success && !More().IsMatch(message) && !NotAnElement().IsMatch(message)
            ? find.Groups["what"].Value.Trim().TrimEnd('.', '!').Trim('"').Trim()
            : null;
    }

    /// <summary>What the model asked to show in a <c>&lt;find&gt;…&lt;/find&gt;</c> block of its reply, in any language the tester used.</summary>
    /// <returns>The trimmed text of the first block, e.g. <c>the login button</c>; null when there is none.</returns>
    public static string? FromReply(string reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var block = Block().Match(reply);
        return block.Success && block.Groups["what"].Value.Trim() is { Length: > 0 } what ? what : null;
    }

    [GeneratedRegex(@"<find>(?<what>.*?)</find>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    internal static partial Regex Block();

    // "find the search button", or without "the" when it ends in a kind of element: "find promotions button".
    [GeneratedRegex(
        @"^\s*find\s+(?<what>(the|a|an)\s+\S.*|\S.*\b(button|link|field|tab|menu|icon|box|checkbox|dropdown|toggle|switch|label|image|logo|bar)s?)\s*[.!]?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Find();

    // "and send me a screenshot", "then take a screenshot of it", "and screenshot it", at the end.
    [GeneratedRegex(
        @"\s*(,\s*)?\b(and|then)\s+(then\s+)?(please\s+)?((send|show|give|take|save|make|get)(\s+me)?\s+(a|the)\s+(screenshot|screen\s+shot|picture|pic|image)(\s+of\s+(it|that|this|them))?|screenshot\s+(it|that|this|them))\s*[.!]?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Screenshot();

    // More than showing it: something to do or check, or a condition.
    [GeneratedRegex(
        @"\?\s*$|\b(scroll|until|even\s+if|even\s+when|if\s+(you|it|there|we|i)|make\s+sure|check\s+(that|if|whether))\b"
        + @"|(\band\b|\bthen\b|,)\s*(then\s+|also\s+|please\s+)*(click|press|type|write|enter|open|check|verify|see|look|tell|show|hover|drag|select|choose|go|delete|close|search|expect|test|use)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex More();

    // "find a bug", "find the problem with logging in", "find the price in the file", "find a way to log in".
    [GeneratedRegex(
        @"^\s*find\s+(the|a|an)\s+(\w+\s+)?(bugs?|problems?|issues?)\s*($|[.!,]|(in|with|on|about|when)\b)|\bin\s+(the|this|my)\s+(\w+\s+)?(file|pdf|document|text)\b|^\s*find\s+(the|a)\s+way\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotAnElement();
}
