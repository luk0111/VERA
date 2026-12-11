using Vera.Core;

namespace Vera.Vision;

/// <summary>
/// Where a pixel of the original screenshot ends up on the processed image, and back. Built step by step by the chain,
/// so a box drawn on the processed image, or a point the model picks there, maps to the right pixel of the screenshot.
/// </summary>
/// <remarks>"Original" means pixels of the captured screenshot: an element's screen bounds minus the window's top-left corner.</remarks>
public sealed class PixelMap
{
    private PixelMap(PixelTransform total) => Total = total;

    public static PixelMap Identity { get; } = new(PixelTransform.Identity);

    /// <summary>All the steps' transforms as one.</summary>
    public PixelTransform Total { get; }

    /// <summary>This map followed by one more step's transform.</summary>
    public PixelMap Then(PixelTransform transform) => new(Total.Then(transform));

    /// <summary>A rectangle of the original screenshot, on the processed image. Parts outside the image stay outside; nothing is clamped.</summary>
    public ScreenRect ToProcessed(ScreenRect rectInOriginal)
    {
        ArgumentNullException.ThrowIfNull(rectInOriginal);
        return new ScreenRect(
            Round((rectInOriginal.X - Total.OffsetX) * Total.ScaleX),
            Round((rectInOriginal.Y - Total.OffsetY) * Total.ScaleY),
            Round(rectInOriginal.Width * Total.ScaleX),
            Round(rectInOriginal.Height * Total.ScaleY));
    }

    /// <summary>A point of the processed image, on the original screenshot.</summary>
    public (int X, int Y) ToOriginal(double x, double y) =>
        (Round((x / Total.ScaleX) + Total.OffsetX), Round((y / Total.ScaleY) + Total.OffsetY));

    /// <summary>A rectangle of the processed image, on the original screenshot (the inverse of <see cref="ToProcessed"/>).</summary>
    public ScreenRect ToOriginal(ScreenRect rectInProcessed)
    {
        ArgumentNullException.ThrowIfNull(rectInProcessed);
        var (left, top) = ToOriginal(rectInProcessed.X, rectInProcessed.Y);
        var (right, bottom) = ToOriginal(rectInProcessed.X + rectInProcessed.Width, rectInProcessed.Y + rectInProcessed.Height);
        return new ScreenRect(left, top, right - left, bottom - top);
    }

    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
