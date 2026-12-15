namespace Vera.Core;

/// <summary>For text recognition that takes pictures only up to a size: how much smaller to read one, and where a place on the smaller copy is on the real one (#31).</summary>
public static class ReadSize
{
    /// <summary>1 when a picture of this size can be read as it is; less when it must be read smaller.</summary>
    public static double Scale(int width, int height, int max) => Math.Min(1, (double)max / Math.Max(1, Math.Max(width, height)));

    /// <summary>The place on the real picture, rounded outwards, so nothing of a private word peeks out of its box.</summary>
    public static ScreenRect Back(double x, double y, double width, double height, double scale)
    {
        var left = (int)Math.Floor(x / scale);
        var top = (int)Math.Floor(y / scale);
        return new ScreenRect(left, top, (int)Math.Ceiling((x + width) / scale) - left, (int)Math.Ceiling((y + height) / scale) - top);
    }
}
