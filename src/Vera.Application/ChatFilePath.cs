using System.Text.RegularExpressions;

namespace Vera.Application;

/// <summary>Spots a file path in a plain chat message ("ia D:\x\spec.pdf ca context"), so the tester needs no <c>/file</c>.</summary>
public static partial class ChatFilePath
{
    /// <summary>
    /// The first absolute path in the message that exists: in quotes, or without them, where spaces are fine (the longest run of words that exists wins).
    /// </summary>
    /// <param name="fileExists">Whether a path is a file VERA can read.</param>
    /// <returns>The path with the whole message as the question; null when there is none, or for a message that starts with <c>/</c>.</returns>
    public static FileCommand? Find(string message, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(fileExists);
        if (message.TrimStart().StartsWith('/'))
        {
            return null;
        }

        foreach (Match quoted in Quoted().Matches(message))
        {
            var path = quoted.Groups["path"].Value.Trim();
            if (StartsPath().IsMatch(path) && fileExists(path))
            {
                return new FileCommand(path, null, message);
            }
        }

        foreach (Match start in Words().Matches(message))
        {
            // A network path only in quotes: a server that doesn't answer would hold up every run of words tried.
            if (!StartsPath().IsMatch(start.Value) || start.Value.TrimStart('"', '\'').StartsWith(@"\\", StringComparison.Ordinal))
            {
                continue;
            }

            var ends = Words().Matches(message, start.Index).Select(w => w.Index + w.Length).Reverse();
            foreach (var end in ends)
            {
                var path = message[start.Index..end].TrimEnd(',', '.', ';', ':', ')', '!', '?', '"', '\'');
                if (fileExists(path))
                {
                    return new FileCommand(path, null, message);
                }
            }
        }

        return null;
    }

    [GeneratedRegex("\"(?<path>[^\"]+)\"|'(?<path>[^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\S+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    // "D:\x", "D:/x", "\\server\share", "/home/x".
    [GeneratedRegex(@"^[""']?([A-Za-z]:[\\/]|\\\\|/)", RegexOptions.CultureInvariant)]
    private static partial Regex StartsPath();
}
