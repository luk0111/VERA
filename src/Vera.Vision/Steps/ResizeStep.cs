using System.Globalization;

using SkiaSharp;

namespace Vera.Vision.Steps;

/// <summary>Scales wider images down to <see cref="MaxWidth"/>, keeping the shape. Narrower images are left as they are, never enlarged.</summary>
internal sealed class ResizeStep(int maxWidth) : IImageStep
{
    public const string StepName = "Resize";

    /// <summary>Wider images cost the model more context and time without helping it.</summary>
    public const int DefaultMaxWidth = 1280;

    public int MaxWidth { get; } = maxWidth;

    public string Name => StepName;

    public IReadOnlyDictionary<string, string> Parameters =>
        new Dictionary<string, string> { ["MaxWidth"] = MaxWidth.ToString(CultureInfo.InvariantCulture) };

    public StepOutput Apply(SKBitmap image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Width <= MaxWidth)
        {
            return new StepOutput(image.Copy(), PixelTransform.Identity);
        }

        var width = MaxWidth;
        var height = Math.Max(1, (int)Math.Round(image.Height * (double)MaxWidth / image.Width, MidpointRounding.AwayFromZero));
        var resized = image.Resize(new SKImageInfo(width, height, image.ColorType, image.AlphaType), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return new StepOutput(resized, new PixelTransform((double)width / image.Width, (double)height / image.Height, 0, 0));
    }
}
