using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Input;

namespace Vera.Adapters.Mac;

/// <summary>
/// One Mac window, read as Pure CV sees it, for recording steps. It is never brought to the front: the tester is using it.
/// The mouse and the window are in points; the picture can have more pixels than that (Retina), so its text is moved to points.
/// </summary>
/// <param name="processAt">The process whose element is at a point; null when macOS doesn't say.</param>
/// <param name="isInFront">Whether the app is the one in front.</param>
internal sealed class MacPictureWindow(
    int processId, nint window, IWindowGeometry geometry, IScreen screen, ITextReader reader, Func<int, int, int?> processAt, Func<bool> isInFront) : IPictureWindow
{
    internal const string OutsideWindow =
        "Skipped a click outside the app's window, e.g. in the menu bar: in Pure Computer Vision VERA sees only the window. " +
        "Use the menu's shortcut instead, e.g. ctrl+s, and delete the step for the menu item if there is one.";

    public bool IsAt(int x, int y) => IsInside(x, y) && (processAt(x, y) is { } process ? process == processId : isInFront());

    public string? WhyUnseen(int x, int y) => processAt(x, y) == processId && !IsInside(x, y) ? OutsideWindow : null;

    public async Task<IReadOnlyList<ScreenText>?> ReadAsync(Action taken)
    {
        // The picture is of the screen: with another app in front it would show that app's text.
        if (geometry.IsMinimized(window) || !isInFront() || Bounds() is not { } bounds)
        {
            return null;
        }

        ScreenFrame frame;
        try
        {
            frame = await screen.ScreenshotAreaAsync(bounds.X, bounds.Y, bounds.Width, bounds.Height).ConfigureAwait(false);
            taken();
        }
        catch (ScreenUnavailableException)
        {
            return null;
        }

        // A reader that can't work at all stops the recording: the console shows why.
        var lines = await reader.ReadAsync(frame.Png, CancellationToken.None).ConfigureAwait(false);
        return [.. lines.Select(l => l.Moved(b => new ScreenRect(
            bounds.X + Points(b.X), bounds.Y + Points(b.Y), Points(b.Width), Points(b.Height))))];

        int Points(int pixels) => (int)Math.Round(pixels / frame.Scale);
    }

    private bool IsInside(int x, int y) => Bounds() is { } b && x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height;

    // Null when the window is gone.
    private ScreenRect? Bounds()
    {
        try
        {
            return geometry.VisibleBounds(window);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
