using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vera.Application;

/// <summary>A task sheet the model wrote without its <c>&lt;task&gt;</c> tags: a JSON object with a goal, at the start of a reply or alone in a code fence.</summary>
internal static partial class UntaggedSheet
{
    /// <summary>Where it is, its code fence included; null when there is none.</summary>
    /// <param name="before">Only a sheet that starts before this place counts: what comes after is the steps' own text, or a sheet with its tags.</param>
    /// <returns><c>Json</c> is null when the object hasn't arrived whole or is broken: nobody knows where it ends, so the place goes to the reply's end.</returns>
    public static (int Index, int Length, string? Json)? Find(string reply, int before)
    {
        foreach (Match start in Starts().Matches(reply))
        {
            if (start.Index >= before)
            {
                break;
            }

            // A line that starts with a fence can't be inside a JSON text, so the object ends before it.
            var from = start.Index + start.Length;
            var isFenced = start.Groups["fence"].Success;
            var fence = isFenced ? reply.IndexOf("\n```", from, StringComparison.Ordinal) : -1;
            if (LengthOf(reply[from..(fence < 0 ? reply.Length : fence)], mayGoOn: fence < 0) is not { } length)
            {
                continue;
            }

            if (length == 0)
            {
                return (start.Index, reply.Length - start.Index, null);
            }

            var end = from + length;
            if (isFenced)
            {
                // With something else in the fence, it is an example the model shows.
                if (FenceEnd().Match(reply, end) is not { Success: true } closing)
                {
                    continue;
                }

                end += closing.Length;
            }

            return (start.Index, end - start.Index, reply.Substring(from, length));
        }

        return null;
    }

    // How long the object at the start of a text is, when it is a sheet; 0 when it is one, or may still become one, but has no end; null for anything else.
    private static int? LengthOf(string text, bool mayGoOn)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, isFinalBlock: false, state: default);
        var hasGoal = false;
        try
        {
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && reader.ValueTextEquals("goal"u8))
                {
                    hasGoal = true;
                }
                else if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 0)
                {
                    return hasGoal ? Encoding.UTF8.GetCharCount(bytes, 0, (int)reader.BytesConsumed) : null;
                }
            }

            return hasGoal || mayGoOn ? 0 : null;
        }
        catch (JsonException)
        {
            return hasGoal ? 0 : null;
        }
    }

    [GeneratedRegex(@"\A\s*(?=\{)|^[ \t]*(?<fence>```)(?>\w*\s*)(?=\{)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Starts();

    // Also a fence that hasn't arrived whole, or that the model forgot to close before the steps, whose tag may still be arriving.
    [GeneratedRegex(@"\G\s*(?:```|`{0,2}\z|(?=<steps>|<s?t?e?p?s?\z))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FenceEnd();
}
