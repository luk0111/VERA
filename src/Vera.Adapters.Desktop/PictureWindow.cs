using Vera.Core;
using Vera.Input;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Vera.Adapters.Desktop;

/// <summary>One window on the screen, read as Pure CV sees it: for Remote Desktop only the remote screen (#156). It is never brought to the front: the tester is using it.</summary>
internal sealed class PictureWindow(nint window, IScreen screen, ITextReader reader) : IPictureWindow
{
    // Remote Desktop's bar at the top in full screen: over the remote screen, but not part of it.
    private const string ConnectionBarClass = "BBarWindowClass";

    private readonly Win32WindowGeometry _geometry = new();

    public bool IsAt(int x, int y)
    {
        try
        {
            var under = PInvoke.GetAncestor(PInvoke.WindowFromPoint(new System.Drawing.Point(x, y)), GET_ANCESTOR_FLAGS.GA_ROOT);
            return IsTheApps(under)
                && ClassOf(under) != ConnectionBarClass
                && _geometry.VisibleBounds(window) is { } b
                && x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height;
        }
        catch (InvalidOperationException)
        {
            // The window is gone.
            return false;
        }
    }

    public async Task<IReadOnlyList<ScreenText>?> ReadAsync(Action taken)
    {
        ReadOnlyMemory<byte> png;
        ScreenRect bounds;
        try
        {
            // The picture is of the screen: with another app in front it would show that app's text.
            if (_geometry.IsMinimized(window) || !IsTheApps(PInvoke.GetForegroundWindow()) || _geometry.VisibleBounds(window) is not { } visible)
            {
                return null;
            }

            bounds = visible;
            png = (await screen.ScreenshotAreaAsync(bounds.X, bounds.Y, bounds.Width, bounds.Height).ConfigureAwait(false)).Png;
            taken();
        }
        catch (Exception e) when (e is InvalidOperationException or ScreenUnavailableException)
        {
            return null;
        }

        // A reader that can't work at all (no OCR language) stops the recording: the console shows why.
        var lines = await reader.ReadAsync(png, CancellationToken.None).ConfigureAwait(false);
        return [.. lines.Select(l => l.Moved(b => b with { X = b.X + bounds.X, Y = b.Y + bounds.Y }))];
    }

    // The window itself, or one that belongs to it: an open menu, a dialog.
    private bool IsTheApps(HWND other) =>
        !other.IsNull && (other == new HWND(window) || PInvoke.GetAncestor(other, GET_ANCESTOR_FLAGS.GA_ROOTOWNER) == new HWND(window));

    private static unsafe string ClassOf(HWND other)
    {
        Span<char> name = stackalloc char[256];
        int length;
        fixed (char* p = name)
        {
            length = PInvoke.GetClassName(other, p, name.Length);
        }

        return new string(name[..Math.Max(length, 0)]);
    }
}
