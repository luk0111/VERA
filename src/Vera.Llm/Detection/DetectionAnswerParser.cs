using System.Text.Json;
using System.Text.RegularExpressions;

using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Llm.Detection;

/// <summary>
/// Reads a model's JSON list of elements with 0-1000 boxes into pixel boxes on the image it saw.
/// </summary>
internal static partial class DetectionAnswerParser
{
    private static readonly string[] Roles =
        ["Button", "Edit", "CheckBox", "RadioButton", "ComboBox", "Hyperlink", "MenuItem", "TabItem", "ListItem", "Slider", "Document"];

    // Other words models use for a place to type. As a Button, typing into it would be refused.
    private static readonly Dictionary<string, string> FieldWords = new(StringComparer.Ordinal)
    {
        ["textbox"] = "Edit",
        ["textfield"] = "Edit",
        ["input"] = "Edit",
        ["inputfield"] = "Edit",
        ["searchbox"] = "Edit",
        ["searchfield"] = "Edit",
        ["editbox"] = "Edit",
        ["textarea"] = "Document",
        ["dropdown"] = "ComboBox",
        ["select"] = "ComboBox",
    };

    /// <returns>Null when the answer is not JSON with an element list (the caller may retry); an empty list when nothing in it is usable.</returns>
    public static IReadOnlyList<DetectedElement>? Parse(string answer, int imageWidth, int imageHeight, int max)
    {
        ArgumentNullException.ThrowIfNull(answer);

        // Models wrap the JSON in prose or a ```json fence: take the outermost array or object.
        var start = answer.IndexOfAny(['[', '{']);
        var end = answer.LastIndexOfAny([']', '}']);
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(answer[start..(end + 1)]);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("elements", out var inner))
            {
                root = inner;
            }

            if (root.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            List<DetectedElement> result = [];
            foreach (var item in root.EnumerateArray())
            {
                if (result.Count >= max)
                {
                    break;
                }

                if (item.ValueKind == JsonValueKind.Object && ReadItem(item, imageWidth, imageHeight) is { } element)
                {
                    result.Add(element);
                }
            }

            return result;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private const double EdgeSlack = 10;

    private static DetectedElement? ReadItem(JsonElement item, int width, int height)
    {
        var format = item.TryGetProperty("box_2d", out var box) ? BoxFormat.YxGemini
            : item.TryGetProperty("bbox_2d", out box) ? BoxFormat.XyQwen
            : (BoxFormat?)null;
        if (format is null || box.ValueKind != JsonValueKind.Array || box.GetArrayLength() != 4)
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
        if (right - left < 1 || bottom - top < 1)
        {
            return null;
        }

        var label = Text(item, "label") ?? Text(item, "name") ?? "";
        var role = Role(Text(item, "role"));

        // A model may call Notepad's whole page a button named "Document": more than a quarter of the picture, named as a place for text, is one to write on.
        if (role == "Button" && (x2 - x1) * (y2 - y1) * 4 > 1000 * 1000 && WritingArea().IsMatch(label))
        {
            role = "Document";
        }

        return new DetectedElement(role, label, new ScreenRect(left, top, right - left, bottom - top));
    }

    private static string Role(string? written)
    {
        var key = new string([.. (written ?? "").Where(char.IsLetter)]).ToLowerInvariant();
        return Roles.FirstOrDefault(r => string.Equals(r, key, StringComparison.OrdinalIgnoreCase)) ?? FieldWords.GetValueOrDefault(key, "Button");
    }

    [GeneratedRegex(@"\b(document|text|editor)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WritingArea();

    private static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
