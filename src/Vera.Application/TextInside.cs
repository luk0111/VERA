using Vera.Core;

namespace Vera.Application;

/// <summary>The text inside an element, also for a box found on the picture, which has no value of its own.</summary>
internal static class TextInside
{
    /// <returns>The element's own value; for a box on the picture without one, the lines read whose middle is inside it, top to bottom,
    /// and "" when none is. Null when it can't be known: nothing was read at all, or the system listed the element without a value.</returns>
    public static string? Of(UiElement element, ScreenState screen)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(screen);
        if (element.Value is not null || element.Source != ElementSource.Vision || screen.Texts.Count == 0)
        {
            return element.Value;
        }

        var box = element.Bounds;
        return string.Join('\n', screen.Texts
            .Where(t => IsMiddleInside(t.Bounds, box))
            .OrderBy(t => t.Bounds.Y)
            .ThenBy(t => t.Bounds.X)
            .Select(t => t.Text));
    }

    private static bool IsMiddleInside(ScreenRect line, ScreenRect box)
    {
        var (x, y) = (line.X + (line.Width / 2), line.Y + (line.Height / 2));
        return x >= box.X && x < box.X + box.Width && y >= box.Y && y < box.Y + box.Height;
    }
}
