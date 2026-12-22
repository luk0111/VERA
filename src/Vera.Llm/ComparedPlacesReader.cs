using System.Text.Json;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Llm;

/// <summary>
/// The part of a question that has the model compare the places a step could mean before it answers, and the reading of it. A small model that writes its answer
/// first only explains it afterwards; written first, the comparison is what it chooses by.
/// </summary>
internal static partial class ComparedPlacesReader
{
    private const int MaxPlaces = 3;
    private const int MaxLength = 80;

    /// <summary>What every JSON answer starts with, right after its first brace.</summary>
    public const string Form = "\"places\": [...], \"choice\": \"<letter>\", \"sure\": true or false, ";

    /// <summary>What the model is told about it. Letters, because a number could be taken for the number of a mark.</summary>
    public const string Instruction = """
        First compare the places the step could mean, then choose the one that does what the step is for: look at what is typed, the next step and the goal, when they are given.
        places: one to three of {"id": "A", "what": "<which place, 2 to 8 words>", "would": "<what would happen if VERA used it, starting with a verb, at most 10 words>"}, with the ids A, B and C. Write only one place when nothing else could be meant.
        choice: the letter of the place you chose; the rest of the answer points at that place. sure: false when another place fits the step just as well.
        """;

    /// <summary>The comparison in an answer; null when there is none or it can't be read: the answer counts without it.</summary>
    public static ComparedPlaces? Read(JsonElement answer)
    {
        if (!answer.TryGetProperty("places", out var list) || list.ValueKind != JsonValueKind.Array
            || Text(answer, "choice") is not { Length: 1 } choice)
        {
            return null;
        }

        var places = new List<PlaceOption>();
        int? chosen = null;
        foreach (var item in list.EnumerateArray().Take(MaxPlaces))
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "what") is not { } what || Text(item, "would") is not { } would)
            {
                return null;
            }

            // Without a letter of its own, a place has the one it would have had.
            var id = Text(item, "id") ?? ((char)('A' + places.Count)).ToString();
            if (chosen is null && id.Equals(choice, StringComparison.OrdinalIgnoreCase))
            {
                chosen = places.Count;
            }

            places.Add(new PlaceOption(what, would));
        }

        return chosen is { } index ? new ComparedPlaces(places, index, !IsFalse(answer, "sure")) : null;
    }

    private static bool IsFalse(JsonElement from, string name) => from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.False;

    private static string? Text(JsonElement from, string name)
    {
        if (!from.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || Spaces().Replace(value.GetString()!, " ").Trim() is not { Length: > 0 } text)
        {
            return null;
        }

        // Not in the middle of a character that takes two.
        return text.Length <= MaxLength ? text : text[..(char.IsHighSurrogate(text[MaxLength - 1]) ? MaxLength - 1 : MaxLength)];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
