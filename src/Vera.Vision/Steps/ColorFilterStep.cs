using SkiaSharp;

namespace Vera.Vision.Steps;

/// <summary>Base for steps that only change colours: same size, pixels stay where they are.</summary>
internal abstract class ColorFilterStep : IImageStep
{
    public abstract string Name { get; }

    public abstract IReadOnlyDictionary<string, string> Parameters { get; }

    public StepOutput Apply(SKBitmap image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var result = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(result))
        using (var paint = new SKPaint())
        {
            using var filter = CreateColorFilter();
            using var imageFilter = CreateImageFilter();
            paint.ColorFilter = filter;
            paint.ImageFilter = imageFilter;
            canvas.Clear(SKColors.Transparent);
            using var source = SKImage.FromBitmap(image);
            canvas.DrawImage(source, 0, 0, SKSamplingOptions.Default, paint);
        }

        return new StepOutput(result, PixelTransform.Identity);
    }

    protected virtual SKColorFilter? CreateColorFilter() => null;

    protected virtual SKImageFilter? CreateImageFilter() => null;
}
