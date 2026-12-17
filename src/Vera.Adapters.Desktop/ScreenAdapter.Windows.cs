using Vera.Input;
using Vera.Vision.Detection;

namespace Vera.Adapters.Desktop;

/// <summary>The Windows side of <see cref="ScreenAdapter"/>: the window comes from Win32. The macOS project has its own geometry.</summary>
public sealed partial class ScreenAdapter
{
    /// <param name="locator">Finds one element by asking "where is X?"; null when the detector's model lists the elements.</param>
    /// <param name="reuseThreshold">How different a window's picture may be from the cached one and still reuse its elements, as in <see cref="Vision.ScreenSimilarity.AlmostSame"/>.</param>
    public ScreenAdapter(IScreen screen, IElementDetector detector, IElementLocator? locator, VisionReadingCache cache, double reuseThreshold)
        : this(screen, detector, locator, cache, reuseThreshold, new Win32WindowGeometry(), TimeProvider.System)
    {
    }
}
