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
    /// <param name="toScreenshot">Turns a point on the image the model saw into the screenshot's pixels (the image chain's <c>PixelMap.ToOriginal</c>); null when the model saw the screenshot itself.</param>
    public static AgentAction? Parse(string reply, IReadOnlyList<UiElement> elements, Func<double, double, (int X, int Y)>? toScreenshot = null)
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

            // Small models fill in targets an action doesn't use (e.g. "done" with 0): only the ones it uses must be right.
            var (usesTarget, usesTo) = type switch
            {
                AgentActionType.Click or AgentActionType.Type or AgentActionType.DoubleClick or AgentActionType.RightClick
                    or AgentActionType.Hover or AgentActionType.Scroll => (true, false),
                AgentActionType.Drag => (true, true),
                _ => (false, false),
            };
            var scroll = type == AgentActionType.Scroll;
            ActionTarget? target = null, to = null;
            if (usesTarget && !TryTarget(root, "target", elements, toScreenshot, scroll, out target))
            {
                return null;
            }

            if (usesTo && !TryTarget(root, "to", elements, toScreenshot, false, out to))
            {
                return null;
            }

            var deltaY = Number(root, "delta_y");
            var deltaX = Number(root, "delta_x");
            var valid = type switch
            {
                AgentActionType.Drag => target is not null && to is not null,

                // Without a target a scroll scrolls the whole window, element 0.
                AgentActionType.Scroll => deltaY != 0 || deltaX != 0,
                _ => !usesTarget || target is not null,
            };
            if (!valid)
            {
                return null;
            }

            if (scroll)
            {
                target ??= ActionTarget.Element(0);
            }

            return new AgentAction(type, target, String(root, "text"), String(root, "reason") ?? "", to, deltaY, deltaX) { Compared = ComparedPlacesReader.Read(root) };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // A number is an element of this screen; {"x":…,"y":…} a point on the image the model saw. False when one is given but isn't on this screen;
    // true with null when none is given.
    private static bool TryTarget(JsonElement root, string name, IReadOnlyList<UiElement> elements, Func<double, double, (int X, int Y)>? toScreenshot, bool orWindow, out ActionTarget? target)
    {
        target = null;
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            // The window, element 0, only for a scroll: a click in its middle would hit whatever happens to be there.
            if (value.TryGetInt32(out var id) && elements.Any(e => e.Id >= (orWindow ? 0 : 1) && e.Id == id))
            {
                target = ActionTarget.Element(id);
            }

            return target is not null;
        }

        if (value.ValueKind != JsonValueKind.Object
            || Coordinate(value, "x") is not { } x || Coordinate(value, "y") is not { } y || x < 0 || y < 0)
        {
            return false;
        }

        // From the image the model saw to the screenshot, then to where the window is, the space element bounds are in.
        var window = elements.FirstOrDefault(e => e.Id == 0)?.Bounds;
        var (shotX, shotY) = toScreenshot is null ? ((int)Math.Round(x, MidpointRounding.AwayFromZero), (int)Math.Round(y, MidpointRounding.AwayFromZero)) : toScreenshot(x, y);
        var point = new ScreenPoint(shotX + (window?.X ?? 0), shotY + (window?.Y ?? 0));
        if (window is not null && (point.X >= window.X + window.Width || point.Y >= window.Y + window.Height))
        {
            return false;
        }

        target = ActionTarget.At(point);
        return true;
    }

    // A coordinate may have decimals; anything that isn't a number makes the point unreadable, never 0.
    private static double? Coordinate(JsonElement point, string name) =>
        point.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var n) && double.IsFinite(n) ? n : null;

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
