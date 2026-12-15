using Vera.Core;
using Vera.Vision;

namespace Vera.Adapters.Desktop;

/// <summary>
/// The latest elements found in each window's picture, so an unchanged window isn't sent to the model again,
/// e.g. by the next adapter a chat or a step run makes. Keeps one reading per window. Safe to use from several threads.
/// </summary>
public sealed class VisionReadingCache
{
    private readonly Lock _lock = new();
    private readonly Dictionary<nint, (ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements)> _readings = [];

    /// <summary>The elements read for <paramref name="window"/> when it was at <paramref name="bounds"/> and looked almost like <paramref name="png"/>.</summary>
    /// <param name="threshold">How different the pictures may be, as in <see cref="ScreenSimilarity.AlmostSame"/>.</param>
    public bool TryGet(nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, double threshold, out IReadOnlyList<UiElement> elements)
    {
        (ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements) reading;
        bool found;
        lock (_lock)
        {
            found = _readings.TryGetValue(window, out reading);
        }

        // Compared outside the lock: decoding two pictures takes a while.
        var same = found && reading.Bounds == bounds && ScreenSimilarity.AlmostSame(reading.Png, png, threshold);
        elements = same ? reading.Elements : [];
        return same;
    }

    /// <summary>Drops every reading, so each window is sent to the model again, e.g. after the tester asks to read it again or picks another model.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _readings.Clear();
        }
    }

    /// <summary>Keeps the elements read for the window, in place of its earlier reading.</summary>
    public void Put(nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, IReadOnlyList<UiElement> elements)
    {
        lock (_lock)
        {
            _readings[window] = (bounds, png, elements);
        }
    }
}
