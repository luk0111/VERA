using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>Where to click an element. Shared with the macOS project, which links this file.</summary>
internal static class ClickPoint
{
    /// <summary>
    /// The point to click for an element, in the window screenshot's pixels: the centre of the part of the element inside the window.
    /// Null when no part of it is inside. Both rectangles must be in the screenshot's pixels.
    /// </summary>
    public static (int X, int Y)? Of(ScreenRect element, ScreenRect window)
    {
        var left = Math.Max(element.X, window.X);
        var top = Math.Max(element.Y, window.Y);
        var right = Math.Min(element.X + element.Width, window.X + window.Width);
        var bottom = Math.Min(element.Y + element.Height, window.Y + window.Height);
        if (right <= left || bottom <= top)
        {
            return null;
        }

        return (left + ((right - left) / 2) - window.X, top + ((bottom - top) / 2) - window.Y);
    }

    /// <summary>
    /// The point to act on for a target of the latest reading, in its screenshot's pixels. Element 0, the window, only when <paramref name="orWindow"/>
    /// (to scroll in it): a click in its middle would hit whatever happens to be there. <paramref name="window"/> and the elements' bounds must be in the same pixels.
    /// </summary>
    /// <exception cref="ActionFailedException">The element isn't on the latest screen, or it or the point is outside the window.</exception>
    public static (int X, int Y) For(ScreenState state, ScreenRect window, ActionTarget target, bool orWindow = false)
    {
        // A point is in the same pixels as the elements' bounds.
        if (target is PointTarget { Point: var p })
        {
            return Of(new ScreenRect(p.X, p.Y, 1, 1), window)
                ?? throw new ActionFailedException($"The point ({p.X}, {p.Y}) is outside the window.");
        }

        var elementId = ((ElementTarget)target).Id;

        var element = state.Elements.FirstOrDefault(e => e.Id >= (orWindow ? 0 : 1) && e.Id == elementId)
            ?? throw new ActionFailedException($"Element {elementId} is not on the latest screen.");
        return Of(element.Bounds, window)
            ?? throw new ActionFailedException($"Element {elementId} is outside the window or off the screen. Move the window fully onto the screen.");
    }
}
