using System.Text.Json;

using Vera.Llm;

namespace Vera.Application;

/// <summary>
/// What the tester ticked to cover, kept per app, so VERA asks once (#31). In <c>privacy.json</c> next to the tester's other settings:
/// <c>{ "apps": { "Shop": ["PrivateText", "Faces"] } }</c>.
/// </summary>
/// <param name="allowUncovered">False when the company requires private text to be covered (<c>Privacy:AllowUncovered</c> in appsettings.json).</param>
public sealed class PrivacyChoices(string filePath, bool allowUncovered)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private static readonly (CoverKinds Kind, string Name)[] Names =
    [
        (CoverKinds.PrivateText, "private text"), (CoverKinds.Faces, "faces"), (CoverKinds.Documents, "ID cards"), (CoverKinds.Codes, "codes"),
        (CoverKinds.Numbers, "numbers"), (CoverKinds.Typed, "typed text"), (CoverKinds.Photos, "photos"),
    ];

    private sealed record Saved(Dictionary<string, string[]?>? Apps);

    public bool AllowUncovered { get; } = allowUncovered;

    /// <summary>What was ticked for <paramref name="app"/>; null when it was never asked, or the answer can't be read. Then the tester is asked again.</summary>
    public async Task<CoverKinds?> LoadAsync(string app, CancellationToken ct) =>
        (await ReadAsync(ct).ConfigureAwait(false)).TryGetValue(app, out var names) && names is not null ? Parse(names) : null;

    public async Task SaveAsync(string app, CoverKinds kinds, CancellationToken ct)
    {
        var apps = await ReadAsync(ct).ConfigureAwait(false);
        apps[app] = [.. Names.Where(n => kinds.HasFlag(n.Kind)).Select(n => n.Kind.ToString())];
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            var stream = File.Create(filePath);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, new Saved(apps), Json, ct).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Saving is best effort; the choice still applies now, and VERA asks again next time.
        }
    }

    /// <summary>The kinds to use: what was ticked, with private text added when the company requires it.</summary>
    public CoverKinds Apply(CoverKinds ticked) => AllowUncovered ? ticked : ticked | CoverKinds.PrivateText;

    /// <summary>For the screen, e.g. "private text, faces".</summary>
    public static string Describe(CoverKinds kinds) =>
        Names.Where(n => kinds.HasFlag(n.Kind)).Select(n => n.Name).ToList() is { Count: > 0 } ticked ? string.Join(", ", ticked) : "NOTHING covered";

    private async Task<Dictionary<string, string[]?>> ReadAsync(CancellationToken ct)
    {
        try
        {
            var stream = File.OpenRead(filePath);
            await using (stream.ConfigureAwait(false))
            {
                return (await JsonSerializer.DeserializeAsync<Saved>(stream, Json, ct).ConfigureAwait(false))?.Apps ?? [];
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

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
