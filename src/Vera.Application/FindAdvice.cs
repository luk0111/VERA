using System.Text.RegularExpressions;

using Vera.Knowledge;

namespace Vera.Application;

/// <summary>What a step does with the element it looks for.</summary>
internal enum StepUse
{
    /// <summary>Clicks or double clicks it.</summary>
    Click,

    /// <summary>Types text into it.</summary>
    Type,
}

/// <summary>
/// The words that tell the model what it is looking for: what VERA will do with the element and what such an element looks like.
/// They are instructions, so they come only from VERA's own files, never from the screen.
/// </summary>
internal static partial class FindAdvice
{
    // What can be typed into; a step doesn't say which of the two it means.
    private static readonly string[] TypedInto = ["text-field", "writing-area"];

    private static readonly char[] Ends = ['"', '\'', '“', '”', '„', '‘', '’', '«', '»', ' ', '.'];

    /// <summary>The advice for one element, one sentence per line.</summary>
    /// <param name="use">What the step does with the element.</param>
    /// <param name="description">The step's words for the element.</param>
    /// <param name="knowledge">What VERA knows about kinds of objects.</param>
    /// <param name="app">The kind of app the element is in.</param>
    /// <param name="doubt">Why the last answer didn't make sense, for a second look; null for the first.</param>
    public static string For(StepUse use, string description, UiKnowledge knowledge, AppKind app, string? doubt = null)
    {
        var lines = new List<string> { use == StepUse.Type ? "VERA will type text into it." : "VERA will click it." };
        var kinds = use == StepUse.Type
            ? TypedInto.Select(id => knowledge.Objects.FirstOrDefault(o => o.Id == id)).OfType<ObjectKind>()
            : Named(description, knowledge);
        lines.AddRange(kinds.Select(k => $"A {k.Id.Replace('-', ' ')} is {k.LooksLike}."));

        if (app.Writes is { } writes && knowledge.MeansMainPlace(description, appMeansIt: use == StepUse.Type))
        {
            lines.Add($"This is {WithArticle(app.Name)}: the place to write is {writes.Description}.");
        }

        if (doubt is not null)
        {
            lines.Add($"Your last answer didn't fit: {doubt}. Look again, and answer the same only if you are sure.");
        }

        return string.Join('\n', lines);
    }

    /// <summary>The name with "a" or "an" before it, e.g. <c>an email app</c>.</summary>
    public static string WithArticle(string name) => $"{("aeiou".Contains(name[0], StringComparison.OrdinalIgnoreCase) ? "an" : "a")} {name}";

    // The one kind the description ends with, e.g. a button for "the Save button". The longest words win: a "radio button" isn't a "button".
    // Only after "the", "a" or "an": without one, the words are the element's own name, e.g. "Next page" or "Add item".
    private static IEnumerable<ObjectKind> Named(string description, UiKnowledge knowledge)
    {
        if (!Article().IsMatch(description))
        {
            return [];
        }

        var words = " " + description.TrimEnd(Ends);
        return knowledge.Objects
            .SelectMany(kind => kind.TesterWords.Select(word => (Kind: kind, Word: word)))
            .Where(x => words.EndsWith(" " + x.Word, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Word.Length)
            .Select(x => x.Kind)
            .Take(1);
    }

    [GeneratedRegex(@"^\s*(the|a|an)\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Article();
}
