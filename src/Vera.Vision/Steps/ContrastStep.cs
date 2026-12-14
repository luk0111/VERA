using System.Globalization;

using SkiaSharp;

namespace Vera.Vision.Steps;

/// <summary>Pushes colours away from mid grey. <see cref="Amount"/> 1 changes nothing, 2 doubles the contrast, below 1 lowers it.</summary>
internal sealed class ContrastStep(double amount) : ColorFilterStep
{
    public const string StepName = "Contrast";

    public const double DefaultAmount = 1.5;

    public double Amount { get; } = amount;

    public override string Name => StepName;

    public override IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["Amount"] = Amount.ToString(CultureInfo.InvariantCulture) };

    protected override SKColorFilter CreateColorFilter()
    {
        // Skia's colour matrix works on 0..1 values: out = in * a + 0.5 * (1 - a).
        var a = (float)Amount;
        var shift = 0.5f * (1 - a);
        return SKColorFilter.CreateColorMatrix(
        [
            a, 0, 0, 0, shift,
            0, a, 0, 0, shift,
            0, 0, a, 0, shift,
            0, 0, 0, 1, 0,
        ]);
    }
}
