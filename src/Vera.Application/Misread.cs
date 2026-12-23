namespace Vera.Application;

/// <summary>Finds text that was read off a picture, where a few letters may be wrong.</summary>
internal static class Misread
{
    // One wrong letter in this many is still the same text; a shorter one has to be read right.
    private const int LettersPerMistake = 5;

    /// <summary>Whether <paramref name="text"/> is somewhere in <paramref name="read"/>, give or take a few letters.</summary>
    public static bool IsIn(string read, string text)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(text);
        var allowed = text.Length / LettersPerMistake;

        // The fewest changes that make the letters so far of the text out of any part of what was read that ends here.
        var costs = Enumerable.Range(0, text.Length + 1).ToArray();
        if (costs[^1] <= allowed)
        {
            return true;
        }

        foreach (var letter in read)
        {
            var diagonal = costs[0];
            for (var i = 1; i < costs.Length; i++)
            {
                (diagonal, costs[i]) = (costs[i], Math.Min(diagonal + (text[i - 1] == letter ? 0 : 1), Math.Min(costs[i], costs[i - 1]) + 1));
            }

            if (costs[^1] <= allowed)
            {
                return true;
            }
        }

        return false;
    }
}
