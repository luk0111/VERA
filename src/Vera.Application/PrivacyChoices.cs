using System.Text.Json;

using Vera.Llm;

namespace Vera.Application;

/// <summary>
/// What the tester ticked to cover, kept per app, so VERA asks once (#31). In <c>privacy.json</c> next to the tester's other settings:
/// <c>{ "apps": { "Shop": ["PrivateText", "Faces"] } }</c>.
/// </summary>
/// <param name="allowUncovered">False when the company requires private text to be covered (<c>Privacy:AllowUncovered</c> in appsettings.json).</param>
public sealed class PrivacyChoices(string filePath, bool allowUncovered) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private static readonly (CoverKinds Kind, string Name)[] Names =
    [
        (CoverKinds.PrivateText, "private text"), (CoverKinds.Faces, "faces"), (CoverKinds.Documents, "ID cards"), (CoverKinds.Codes, "codes"),
        (CoverKinds.Numbers, "numbers"), (CoverKinds.Typed, "typed text"), (CoverKinds.Photos, "photos"),
    ];

    private sealed record Saved(Dictionary<string, string[]?>? Apps);

    private readonly SavedFile<Saved> _file = new(filePath, () => new Saved(null), Json);

    public bool AllowUncovered { get; } = allowUncovered;

    /// <summary>What was ticked for <paramref name="app"/>; null when it was never asked, or the answer can't be read. Then the tester is asked again.</summary>
    public async Task<CoverKinds?> LoadAsync(string app, CancellationToken ct) =>
        (await _file.LoadAsync(ct).ConfigureAwait(false)).Apps?.TryGetValue(app, out var names) == true && names is not null ? Parse(names) : null;

    /// <summary>Best effort: when it can't be saved the choice still applies now, and VERA asks again next time.</summary>
    public Task SaveAsync(string app, CoverKinds kinds, CancellationToken ct) => _file.UpdateAsync(
        saved => new Saved(new Dictionary<string, string[]?>(saved.Apps ?? [])
        {
            [app] = [.. Names.Where(n => kinds.HasFlag(n.Kind)).Select(n => n.Kind.ToString())],
        }),
        ct);

    public void Dispose() => _file.Dispose();

    /// <summary>The kinds to use: what was ticked, with private text added when the company requires it.</summary>
    public CoverKinds Apply(CoverKinds ticked) => AllowUncovered ? ticked : ticked | CoverKinds.PrivateText;

    /// <summary>For the screen, e.g. "private text, faces".</summary>
    public static string Describe(CoverKinds kinds) =>
        Names.Where(n => kinds.HasFlag(n.Kind)).Select(n => n.Name).ToList() is { Count: > 0 } ticked ? string.Join(", ", ticked) : "NOTHING covered";

    // A name it doesn't know may be a misspelt "PrivateText": asking again is safer than leaving it out.
    private static CoverKinds? Parse(string[] names)
    {
        var kinds = CoverKinds.None;
        foreach (var name in names)
        {
            var known = Names.FirstOrDefault(n => string.Equals(n.Kind.ToString(), name, StringComparison.OrdinalIgnoreCase)).Kind;
            if (known == CoverKinds.None)
            {
                return null;
            }

            kinds |= known;
        }

        return kinds;
    }
}
