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

        if (root.TryGetProperty("pick", out var pick))
        {
            // A number that isn't marked would click somewhere nobody chose.
            return pick.ValueKind == JsonValueKind.Number && pick.TryGetInt32(out var number) && numbers.Contains(number)
                ? new Picked(number, reason)
                : null;
        }

        if (root.TryGetProperty("box_2d", out var box) || root.TryGetProperty("bbox_2d", out box))
        {
            return ReadBox(box, format, width, height) is { } bounds
                ? new Boxed(new DetectedElement(Text(root, "role") ?? defaultRole, Text(root, "label") ?? "", bounds), reason)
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

    private static string? Text(JsonElement item, string key) =>
        item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
