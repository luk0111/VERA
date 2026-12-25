using Avalonia;

namespace Vera.Desktop.Views;

/// <summary>
/// Finds the place of the floating icon, and of VERA's window when it opens beside it.
/// Screens are working areas, without the taskbar or menu bar, and there is always at least one.
/// </summary>
internal static class BesideIcon
{
    private const int Gap = 12;

    /// <summary>The first place of the icon: at the right edge, 40 % of the way down.</summary>
    public static PixelPoint Start(PixelRect screen, int size) =>
        new(screen.Right - Gap - size, screen.Y + (screen.Height * 2 / 5));

    /// <summary>The saved place, moved onto the nearest screen when it isn't fully on it.</summary>
    public static PixelPoint Keep(PixelPoint saved, IReadOnlyList<PixelRect> screens, int size)
    {
        var center = new PixelPoint(saved.X + (size / 2), saved.Y + (size / 2));
        var screen = screens.MinBy(s => Distance(s, center));
        return new PixelPoint(
            Math.Clamp(saved.X, screen.X, Math.Max(screen.X, screen.Right - size)),
            Math.Clamp(saved.Y, screen.Y, Math.Max(screen.Y, screen.Bottom - size)));
    }

    /// <summary>VERA's window: left of the icon when it fits, else right of it, else as far as the screen allows.</summary>
    /// <param name="icon">The icon's window.</param>
    /// <param name="screens">The screens, in the same units as <paramref name="icon"/>.</param>
    /// <param name="width">How wide VERA's window is.</param>
    /// <param name="height">How tall it would like to be; it gets less on a small screen.</param>
    public static PixelRect Panel(PixelRect icon, IReadOnlyList<PixelRect> screens, int width, int height)
    {
        var screen = screens.FirstOrDefault(s => s.Contains(icon.Center), screens[0]);
        var tall = Math.Min(height, screen.Height - (2 * Gap));
        var top = Math.Clamp(icon.Y, screen.Y + Gap, Math.Max(screen.Y + Gap, screen.Bottom - Gap - tall));
        var left = icon.X - Gap - width;
        var right = icon.Right + Gap;
        var x = left >= screen.X + Gap ? left
            : right + width <= screen.Right - Gap ? right
            : Math.Clamp(left, screen.X + Gap, Math.Max(screen.X + Gap, screen.Right - Gap - width));
        return new PixelRect(x, top, width, tall);
    }

    private static long Distance(PixelRect r, PixelPoint p)
    {
        long x = p.X - Math.Clamp(p.X, r.X, r.Right);
        long y = p.Y - Math.Clamp(p.Y, r.Y, r.Bottom);
        return (x * x) + (y * y);
    }
}
