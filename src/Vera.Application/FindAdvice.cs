using System.Text.RegularExpressions;

using Vera.Core;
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

    // Words of a step that say how things lie, not what they are called. A thing on the screen can still have one for its text.
    private static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "from", "with", "next", "under", "above", "below", "near", "left", "right", "top", "bottom", "first", "second", "third", "last", "that", "this", "its",
    };

    private static readonly char[] Ends = ['"', '\'', '“', '”', '„', '‘', '’', '«', '»', ' ', '.'];

    /// <summary>The advice for one element, one sentence per line.</summary>
    /// <param name="use">What the step does with the element.</param>
    /// <param name="description">The step's words for the element.</param>
    /// <param name="knowledge">What VERA knows about kinds of objects.</param>
    /// <param name="app">The kind of app the element is in.</param>
    /// <param name="doubt">Why the last answer didn't make sense, for a second look; null for the first.</param>
    /// <param name="shown">What the screen shows, to tell when a name in the step is there more than once.</param>
    public static string For(StepUse use, string description, UiKnowledge knowledge, AppKind app, string? doubt = null, IReadOnlyList<UiElement>? shown = null)
    {
        var lines = new List<string> { use == StepUse.Type ? "VERA will type text into it." : "VERA will click it." };
        var kinds = use == StepUse.Type
            ? TypedInto.Select(id => knowledge.Objects.FirstOrDefault(o => o.Id == id)).OfType<ObjectKind>()
            : Named(description, knowledge);
        lines.AddRange(kinds.Select(k => $"A {k.Id.Replace('-', ' ')} is {k.LooksLike}."));

        if (app.Writes is { } writes && knowledge.MeansMainPlace(description, app, types: use == StepUse.Type))
        {
            lines.Add($"This is {WithArticle(app.Name)}: the place to write is {writes.Description}.");
        }

        if (shown is not null && Repeated(description, knowledge, shown) is var (name, times))
        {
            lines.Add($"\"{name}\" is on the screen {times} times. Compare these places before you choose. One that looks greyed out can't be used.");
        }

        if (doubt is not null)
        {
            lines.Add($"Your last answer didn't fit: {doubt}. Look again, and answer the same only if you are sure.");
        }

        return string.Join('\n', lines);
    }

    /// <summary>The name with "a" or "an" before it, e.g. <c>an email app</c>.</summary>
    public static string WithArticle(string name) => $"{("aeiou".Contains(name[0], StringComparison.OrdinalIgnoreCase) ? "an" : "a")} {name}";

    // The longest name in the step's own words that the screen shows at more than one place.
    private static (string Name, int Times)? Repeated(string description, UiKnowledge knowledge, IReadOnlyList<UiElement> shown) =>
        NamedIn(description, knowledge, shown).Select(n => (n.Name, Times: Places(n.Elements))).Where(n => n.Times > 1).Cast<(string, int)?>().FirstOrDefault();

    /// <summary>The names on the screen that are in the step's own words too, the longest first, written as the step writes them, with the elements called that.</summary>
    public static IEnumerable<(string Name, IReadOnlyList<UiElement> Elements)> NamedIn(string description, UiKnowledge knowledge, IReadOnlyList<UiElement> shown) =>
        shown
            .Where(e => e.Id >= 1 && e.Name.Trim() is { Length: >= 3 } name && !SmallWords.Contains(name) && !knowledge.Objects.Any(o => o.TesterWords.Contains(name, StringComparer.OrdinalIgnoreCase)))
            .GroupBy(e => e.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Key.Length)
            .Select(g => (Name: InWords(description, g.Key), Elements: (IReadOnlyList<UiElement>)[.. g]))
            .Where(n => n.Name is not null)!;

    /// <summary>Whether a step's words are just this name, perhaps with an article and the kind of object: nothing tells one place with that name from another.</summary>
    public static bool SaysOnly(string description, string name, UiKnowledge knowledge)
    {
        if (InWords(description, name) is not { } said)
        {
            return false;
        }

        var rest = Article().Replace(description, "").Replace(said, "", StringComparison.Ordinal).Trim(Ends);
        return rest.Length == 0 || knowledge.Objects.Any(o => o.TesterWords.Contains(rest, StringComparer.OrdinalIgnoreCase));
    }

    private static string? InWords(string description, string name) =>
        Regex.Match(description, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant) is { Success: true } match
            ? match.Value : null;

    // A button and the text on it lie on each other: one place.
    private static int Places(IEnumerable<UiElement> elements)
    {
        var places = new List<ScreenRect>();
        foreach (var bounds in elements.Select(e => e.Bounds))
        {
            if (!places.Any(p => Holds(p, bounds) || Holds(bounds, p)))
            {
                places.Add(bounds);
            }
        }

        return places.Count;
    }

    /// <summary>Whether the middle of <paramref name="inner"/> is in <paramref name="r"/>.</summary>
    public static bool Holds(ScreenRect r, ScreenRect inner)
    {
        var (x, y) = (inner.X + (inner.Width / 2), inner.Y + (inner.Height / 2));
        return x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
    }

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
