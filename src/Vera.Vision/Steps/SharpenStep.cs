using System.Globalization;

using SkiaSharp;

namespace Vera.Vision.Steps;

/// <summary>Makes edges crisper with a 3×3 sharpen kernel. <see cref="Amount"/> 0 changes nothing.</summary>
internal sealed class SharpenStep(double amount) : ColorFilterStep
{
    public const string StepName = "Sharpen";

    public const double DefaultAmount = 1.0;

    public double Amount { get; } = amount;

    public override string Name => StepName;

    public override IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["Amount"] = Amount.ToString(CultureInfo.InvariantCulture) };

    protected override SKImageFilter? CreateImageFilter()
    {
        if (Amount == 0)
        {
            return null;
        }

        var a = (float)Amount;
        float[] kernel =
        [
            0, -a, 0,
            -a, 1 + (4 * a), -a,
            0, -a, 0,
        ];
        return SKImageFilter.CreateMatrixConvolution(new SKSizeI(3, 3), kernel, 1, 0, new SKPointI(1, 1), SKShaderTileMode.Clamp, false);
    }
}
