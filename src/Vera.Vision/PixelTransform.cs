namespace Vera.Vision;

/// <summary>
/// How one step moves pixels: <c>processed = (input - offset) * scale</c>. A crop sets the offset, a resize the scale,
/// and a filter that only changes colours is <see cref="Identity"/>.
/// </summary>
public readonly record struct PixelTransform(double ScaleX, double ScaleY, double OffsetX, double OffsetY)
{
    public static PixelTransform Identity { get; } = new(1, 1, 0, 0);

    /// <summary>This transform followed by <paramref name="next"/>, as one transform.</summary>
    public PixelTransform Then(PixelTransform next) =>
        // ((x - o1) * s1 - o2) * s2 = (x - (o1 + o2 / s1)) * (s1 * s2)
        new(ScaleX * next.ScaleX, ScaleY * next.ScaleY, OffsetX + (next.OffsetX / ScaleX), OffsetY + (next.OffsetY / ScaleY));
}
