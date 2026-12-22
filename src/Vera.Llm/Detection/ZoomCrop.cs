using Vera.Core;

namespace Vera.Llm.Detection;

/// <summary>The part of a picture to enlarge so the model can look at a small element up close.</summary>
internal static class ZoomCrop
{
    /// <summary>The smallest side of a crop: smaller, the model loses what is around the element.</summary>
    public const int MinSide = 240;

    /// <summary>How much bigger than the element's larger side the crop is.</summary>
    public const int Margin = 4;

    /// <summary>
    /// A square around the middle of <paramref name="box"/>, with a side of 4 times the box's larger side and at least 240 pixels.
    /// Near an edge the square is moved, not shrunk, to stay inside the picture; it is shrunk only when the picture is smaller than it.
    /// </summary>
    public static ScreenRect Around(ScreenRect box, int pictureWidth, int pictureHeight)
    {
        ArgumentNullException.ThrowIfNull(box);
        var side = Math.Max(Margin * Math.Max(box.Width, box.Height), MinSide);
        side = Math.Min(side, Math.Min(pictureWidth, pictureHeight));

        var centreX = box.X + (box.Width / 2);
        var centreY = box.Y + (box.Height / 2);
        var x = Math.Clamp(centreX - (side / 2), 0, pictureWidth - side);
        var y = Math.Clamp(centreY - (side / 2), 0, pictureHeight - side);
        return new ScreenRect(x, y, side, side);
    }
}
