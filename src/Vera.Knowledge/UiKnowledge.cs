using System.Text.Json;

namespace Vera.Knowledge;

/// <summary>What VERA knows about the objects on a screen, read from JSON files.</summary>
public sealed partial class UiKnowledge
{
    // A misspelled property must not be skipped without a word.
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    private static readonly Lazy<UiKnowledge> BuiltIn = new(() => Read(Embedded("Objects")));

    // By role as written, and by role or model word with only its letters.
    private readonly Dictionary<string, ObjectKind> _byRole = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ObjectKind> _byWord = new(StringComparer.OrdinalIgnoreCase);

    private UiKnowledge(IReadOnlyList<ObjectKind> objects) => Objects = objects;

    /// <summary>What the files that come with VERA say, read once.</summary>
    public static UiKnowledge Default => BuiltIn.Value;

    /// <summary>The kinds of objects VERA knows.</summary>
    public IReadOnlyList<ObjectKind> Objects { get; }

    /// <summary>Reads the kinds from the text of their files.</summary>
    /// <exception cref="FormatException">A file isn't right; the message starts with its name.</exception>
    public static UiKnowledge Read(IEnumerable<(string File, string Json)> objects)
    {
        var kinds = new List<ObjectKind>();
        var knowledge = new UiKnowledge(kinds);
        foreach (var (file, json) in objects)
        {
            var kind = ReadObject(file, json);
            kinds.Add(kind);
            foreach (var role in kind.Roles)
                knowledge._byRole.TryAdd(role, kind);
            // A word two files share would leave VERA to guess which kind is meant.
            foreach (var word in kind.Roles.Concat(kind.ModelWords))
                if (!knowledge._byWord.TryAdd(Letters(word), kind) && knowledge._byWord[Letters(word)] != kind)
                    throw new FormatException($"{file}: \"{word}\" is already in another file.");
        }

        return knowledge;
    }

    /// <summary>The kind that has this role, written exactly so; null when none does.</summary>
    public ObjectKind? KindOf(string role) => _byRole.GetValueOrDefault(role);

    /// <summary>VERA's role for a model's word, such as Edit for "text_field"; null when unknown.</summary>
    public string? RoleOf(string? modelWord) =>
        modelWord is null ? null : _byWord.GetValueOrDefault(Letters(modelWord))?.Role;

    private static bool HasBlank(IReadOnlyList<string>? words) => words?.Any(string.IsNullOrWhiteSpace) == true;

    private static string Letters(string word) => string.Concat(word.Where(char.IsLetter));

    private static ObjectKind ReadObject(string file, string json)
    {
        ObjectKind? kind;
        try
        {
            kind = JsonSerializer.Deserialize<ObjectKind>(json, Json);
        }
        catch (JsonException e)
        {
            throw new FormatException($"{file}: {e.Message}", e);
        }

        // The serializer leaves out what a file leaves out as null.
        if (kind is null || string.IsNullOrWhiteSpace(kind.Id) || string.IsNullOrWhiteSpace(kind.LooksLike)
            || kind.Roles is not { Count: > 0 } || kind.Can is null
            || HasBlank(kind.Roles) || HasBlank(kind.Can) || HasBlank(kind.ModelWords) || HasBlank(kind.TesterWords))
            throw new FormatException($"{file}: id, roles, can and looksLike are needed, with no empty words.");

        return kind with { ModelWords = kind.ModelWords ?? [], TesterWords = kind.TesterWords ?? [] };
    }

    // The files of one folder, built into this library.
    private static IEnumerable<(string File, string Json)> Embedded(string folder)
    {
        var assembly = typeof(UiKnowledge).Assembly;
        var prefix = $"{assembly.GetName().Name}.{folder}.";
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            yield return (name[prefix.Length..], reader.ReadToEnd());
        }
    }
}
