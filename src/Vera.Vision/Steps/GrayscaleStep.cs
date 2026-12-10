using SkiaSharp;

namespace Vera.Vision.Steps;

/// <summary>Removes colour, weighting red, green and blue as the eye does (Rec. 709).</summary>
internal sealed class GrayscaleStep : ColorFilterStep
{
    public const string StepName = "Grayscale";

    public override string Name => StepName;

    public override IReadOnlyDictionary<string, string> Parameters { get; } = new Dictionary<string, string>();

    protected override SKColorFilter CreateColorFilter() => SKColorFilter.CreateColorMatrix(
    [
        0.2126f, 0.7152f, 0.0722f, 0, 0,
        0.2126f, 0.7152f, 0.0722f, 0, 0,
        0.2126f, 0.7152f, 0.0722f, 0, 0,
        0, 0, 0, 1, 0,
    ]);
}
