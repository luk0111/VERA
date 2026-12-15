using System.Collections;

namespace Vera.Llm;

/// <summary>What to hide besides what VERA recognises by itself (#30, #31): the tester's own words, and the company's label words, whose values are private.</summary>
/// <param name="words">Hidden wherever they are, e.g. a username (<c>Privacy:HideWords</c>).</param>
/// <param name="labels">Words before a private value, e.g. "cod client" (<c>Privacy:Labels</c>): the value is hidden, not the word.</param>
public sealed class HideWordCollection(IReadOnlyCollection<string> words, IReadOnlyCollection<string> labels) : IReadOnlyCollection<string>
{
    public IReadOnlyCollection<string> Labels { get; } = labels;

    public int Count => words.Count;

    public IEnumerator<string> GetEnumerator() => words.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
