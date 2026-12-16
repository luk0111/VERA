using Avalonia;

namespace Vera.Desktop.Views;

/// <summary>
/// Finds room for VERA's window during a test. Pictures of the app copy what is on the screen and clicks land on what is in front,
/// so VERA's normal window is never put over the app. Without room <see cref="FloatingRunWindow"/> is, which takes care of both.
/// </summary>
internal static class BesideApp
{
    private const int Gap = 12;

    /// <param name="app">The app's window.</param>
    /// <param name="screens">Each screen without its taskbar or menu bar, in the same units as <paramref name="app"/>.</param>
    /// <param name="width">How wide VERA's window has to be.</param>
    /// <param name="height">How tall it would like to be; it gets less on a small screen.</param>
    /// <returns>A place beside the app, else on another screen; null when there is none.</returns>
    public static PixelRect? Find(PixelRect app, IReadOnlyList<PixelRect> screens, int width, int height)
    {
        // The screen most of the app is on comes first: that is where the tester looks.
        foreach (var screen in screens.OrderByDescending(s => Area(s.Intersect(app))))
        {
            var tall = Math.Min(height, screen.Height - (2 * Gap));
            var top = Math.Clamp(app.Y, screen.Y + Gap, Math.Max(screen.Y + Gap, screen.Bottom - Gap - tall));
            if (Area(screen.Intersect(app)) == 0)
            {
                if (screen.Width >= width + (2 * Gap))
                {
                    return new PixelRect(screen.Right - Gap - width, screen.Y + Gap, width, tall);
                }

                continue;
            }

            if (screen.Right - app.Right >= width + (2 * Gap))
            {
                return new PixelRect(app.Right + Gap, top, width, tall);
            }

            if (app.X - screen.X >= width + (2 * Gap))
            {
                return new PixelRect(app.X - Gap - width, top, width, tall);
            }
        }

        return null;
    }

    /// <summary>The bottom right corner of an app that leaves no room beside it: menus and toolbars are at the top.</summary>
    public static PixelRect Over(PixelRect app, IReadOnlyList<PixelRect> screens, int width, int height)
    {
        var screen = screens.OrderByDescending(s => Area(s.Intersect(app))).FirstOrDefault(app);
        var part = screen.Intersect(app) is var seen && Area(seen) > 0 ? seen : screen;
        var tall = Math.Min(height, part.Height - (2 * Gap));
        return new PixelRect(Math.Max(part.X, part.Right - Gap - width), part.Bottom - Gap - tall, width, tall);
    }

    private static long Area(PixelRect r) => r.Width <= 0 || r.Height <= 0 ? 0 : (long)r.Width * r.Height;
}
