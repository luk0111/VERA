using System.Text.Json;

using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Llm.Detection;

/// <summary>
/// Reads a model's answer to "where is X?": a marked number, a 0-1000 box, "not there" or "gave up".
/// </summary>
internal static class LocateAnswerParser
{
    private const double EdgeSlack = 10;

    /// <param name="format">Which way the model orders the numbers of a box.</param>
    /// <param name="imageWidth">The width of the picture the model saw, for turning the box into pixels.</param>
    /// <param name="imageHeight">The height of the picture the model saw.</param>
    /// <param name="numbers">The numbers marked on the picture: a pick of any other number is not an answer.</param>
    /// <param name="defaultRole">The role of a box the model gave no role for.</param>
    /// <returns>Null when the answer is not one of the four kinds, or points at nothing real (the caller may retry).</returns>
    public static LocateAnswer? Parse(string answer, BoxFormat format, int imageWidth, int imageHeight, IReadOnlyCollection<int> numbers, string defaultRole = "Button")
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(numbers);

        // Models wrap the JSON in prose or a ```json fence: take the outermost object.
        var start = answer.IndexOf('{', StringComparison.Ordinal);
        var end = answer.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(answer[start..(end + 1)]);
            var root = json.RootElement;
            return root.ValueKind == JsonValueKind.Object ? Read(root, format, imageWidth, imageHeight, numbers, defaultRole) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static LocateAnswer? Read(JsonElement root, BoxFormat format, int width, int height, IReadOnlyCollection<int> numbers, string defaultRole)
    {
        var reason = Text(root, "reason") ?? "";

        // A key set to null is a model filling in every key: it is left out, and the next kind of answer counts.
        var hasBox = Given(root, "box_2d", out var box) || Given(root, "bbox_2d", out box);
        if (Given(root, "pick", out var pick))
        {
            // A number that isn't marked would click somewhere nobody chose; a box next to it is still where the model sees the element.
            if (WholeNumber(pick) is { } number && numbers.Contains(number))
            {
                return new Picked(number, reason);
            }

            if (!hasBox)
            {
                return null;
            }
        }

        if (hasBox)
        {
            return ReadBox(box, format, width, height) is { } bounds
                ? new Boxed(new DetectedElement(Role(Text(root, "role")) ?? defaultRole, Text(root, "label") ?? "", bounds), reason)
                : null;
        }

        if (root.TryGetProperty("found", out var found) && found.ValueKind == JsonValueKind.False)
        {
            return new NotThere(reason);
        }

        if (root.TryGetProperty("gave_up", out var gaveUp) && gaveUp.ValueKind == JsonValueKind.True)
        {
            return new GaveUp(reason);
        }

        return null;
    }

    private static ScreenRect? ReadBox(JsonElement box, BoxFormat format, int width, int height)
    {
        if (box.ValueKind != JsonValueKind.Array || box.GetArrayLength() != 4)
        {
            return null;
        }

        var v = new double[4];
        var i = 0;
        foreach (var n in box.EnumerateArray())
        {
            // A little past the edge is the model's rounding: kept inside the image. Far past it, the box is nonsense.
            if (n.ValueKind != JsonValueKind.Number || !n.TryGetDouble(out v[i]) || v[i] is < -EdgeSlack or > 1000 + EdgeSlack)
            {
                return null;
            }

            v[i] = Math.Clamp(v[i], 0, 1000);
            i++;
        }

        var (x1, y1, x2, y2) = format == BoxFormat.YxGemini ? (v[1], v[0], v[3], v[2]) : (v[0], v[1], v[2], v[3]);
        if (x1 >= x2 || y1 >= y2)
        {
            return null;
        }

        int Px(double value, int size) => (int)Math.Round(value / 1000 * size, MidpointRounding.AwayFromZero);
        var (left, top, right, bottom) = (Px(x1, width), Px(y1, height), Px(x2, width), Px(y2, height));
        return right - left < 1 || bottom - top < 1 ? null : new ScreenRect(left, top, right - left, bottom - top);
    }

    // 3 and 3.0 are the same number; 2.5 is no number on the picture.
    private static int? WholeNumber(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        if (value.TryGetInt32(out var number))
        {
            return number;
        }

        return value.TryGetDouble(out var d) && d == Math.Floor(d) && d is >= int.MinValue and <= int.MaxValue ? (int)d : null;
    }

    /// <summary>The role a model wrote, as one of the names VERA knows: "TextBox" and "input" are an Edit, "button" a Button. A role VERA doesn't know is kept as written; text, like no role, is null.</summary>
    internal static string? Role(string? written)
    {
        if (string.IsNullOrWhiteSpace(written))
        {
            return null;
        }

        var key = new string([.. written.Where(char.IsLetter)]).ToLowerInvariant();
        return TextRoles.Contains(key) ? null : Roles.TryGetValue(key, out var role) ? role : written.Trim();
    }

    // Text the model points at is something to act on, never a line VERA read ("Text" is the role of those lines, and "ReadText" of those read with OCR):
    // it gets the default role, so a field's label or placeholder is the field when a field is wanted, and a Button otherwise.
    private static readonly HashSet<string> TextRoles = new(StringComparer.Ordinal) { "text", "label", "statictext", "readtext" };

    private static readonly Dictionary<string, string> Roles = new(StringComparer.Ordinal)
    {
        ["button"] = "Button",
        ["edit"] = "Edit",
        ["textbox"] = "Edit",
        ["textfield"] = "Edit",
        ["input"] = "Edit",
        ["inputfield"] = "Edit",
        ["searchbox"] = "Edit",
        ["searchfield"] = "Edit",
        ["editbox"] = "Edit",
        ["textarea"] = "Document",
        ["document"] = "Document",
        ["combobox"] = "ComboBox",
        ["dropdown"] = "ComboBox",
        ["select"] = "ComboBox",
        ["checkbox"] = "CheckBox",
        ["radiobutton"] = "RadioButton",
        ["hyperlink"] = "Hyperlink",
        ["link"] = "Hyperlink",
        ["menuitem"] = "MenuItem",
        ["tabitem"] = "TabItem",
        ["listitem"] = "ListItem",
        ["slider"] = "Slider",
    };

    private static bool Given(JsonElement root, string key, out JsonElement value) =>
        root.TryGetProperty(key, out value) && value.ValueKind != JsonValueKind.Null;

    private static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
