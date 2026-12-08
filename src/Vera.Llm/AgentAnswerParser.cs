using System.Text.Json;

using Vera.Core;

namespace Vera.Llm;

/// <summary>
/// Reads the model's JSON answer into one <see cref="AgentAction"/>, or null when it is not a valid action for this screen.
/// It reads every action VERA has, though the prompt offers only some of them for now.
/// </summary>
internal static class AgentAnswerParser
{
    /// <param name="elements">Element 0 is the window, as the adapter read it.</param>
    /// <param name="imageScale">How much the image the model saw was shrunk from the screenshot (see <see cref="SetOfMarks"/>): a point it gives is on that image.</param>
    public static AgentAction? Parse(string reply, IReadOnlyList<UiElement> elements, double imageScale = 1)
    {
        ArgumentNullException.ThrowIfNull(reply);
        ArgumentNullException.ThrowIfNull(elements);

        // Small models often wrap the JSON in prose or a ```json fence.
        var start = reply.IndexOf('{', StringComparison.Ordinal);
        var end = reply.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            using var json = JsonDocument.Parse(reply[start..(end + 1)]);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Type(String(root, "action")) is not { } type)
            {
                return null;
            }

            var target = Target(root, "target", elements, imageScale, out var targetGiven);
            var to = Target(root, "to", elements, imageScale, out _);
            if (targetGiven && target is null)
            {
                return null;
            }

            var deltaY = Number(root, "delta_y");
            var deltaX = Number(root, "delta_x");
            var valid = type switch
            {
                AgentActionType.Click or AgentActionType.Type or AgentActionType.DoubleClick or AgentActionType.RightClick or AgentActionType.Hover => target is not null,
                AgentActionType.Drag => target is not null && to is not null,

                // Without a target a scroll scrolls the whole window, element 0.
                AgentActionType.Scroll => deltaY != 0 || deltaX != 0,
                _ => true,
            };
            if (!valid)
            {
                return null;
            }

            if (type == AgentActionType.Scroll)
            {
                target ??= ActionTarget.Element(0);
            }

            return new AgentAction(type, target, String(root, "text"), String(root, "reason") ?? "", to, deltaY, deltaX);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A number is an element of this screen; {"x":…,"y":…} a point on the image the model saw. Null when there is none or it isn't on this screen.
    private static ActionTarget? Target(JsonElement root, string name, IReadOnlyList<UiElement> elements, double imageScale, out bool given)
    {
        given = root.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
        if (!given)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            // The window, element 0, only for a scroll: VERA adds it itself.
            return value.TryGetInt32(out var id) && elements.Any(e => e.Id > 0 && e.Id == id) ? ActionTarget.Element(id) : null;
        }

        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("x", out _) || !value.TryGetProperty("y", out _) || imageScale <= 0)
        {
            return null;
        }

        var (x, y) = (Number(value, "x"), Number(value, "y"));
        if (x < 0 || y < 0)
        {
            return null;
        }

        // From the image the model saw to the screenshot, then to where the window is, the space element bounds are in.
        var window = elements.FirstOrDefault(e => e.Id == 0)?.Bounds;
        var point = new ScreenPoint(
            (int)Math.Round(x / imageScale) + (window?.X ?? 0),
            (int)Math.Round(y / imageScale) + (window?.Y ?? 0));
        return window is null || (point.X < window.X + window.Width && point.Y < window.Y + window.Height) ? ActionTarget.At(point) : null;
    }

    private static int Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : 0;

    private static string? String(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static AgentActionType? Type(string? action) => action?.ToUpperInvariant() switch
    {
        "CLICK" => AgentActionType.Click,
        "TYPE" => AgentActionType.Type,
        "PRESS_KEY" => AgentActionType.PressKey,
        "WAIT" => AgentActionType.Wait,
        "DONE" => AgentActionType.Done,
        "FAIL" => AgentActionType.Fail,
        "DOUBLE_CLICK" => AgentActionType.DoubleClick,
        "RIGHT_CLICK" => AgentActionType.RightClick,
        "HOVER" => AgentActionType.Hover,
        "SCROLL" => AgentActionType.Scroll,
        "DRAG" => AgentActionType.Drag,
        "GIVE_UP" => AgentActionType.GiveUp,
        _ => null,
    };
}
