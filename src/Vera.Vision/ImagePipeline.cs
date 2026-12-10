using SkiaSharp;

namespace Vera.Vision;

/// <summary>
/// The chain of image steps every screenshot goes through before the model sees it. Which steps run, in what order,
/// comes from the <c>Vision:Steps</c> settings, so the team can try combinations without a rebuild.
/// </summary>
public sealed class ImagePipeline
{
    public ImagePipeline(IReadOnlyList<IImageStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        Steps = [.. steps];
    }

    /// <summary>Only <c>Resize</c> to 1280 pixels wide: what VERA sent before the chain existed.</summary>
    public static ImagePipeline Default { get; } = From([new StepSpec("Resize", new Dictionary<string, string>())]);

    public IReadOnlyList<IImageStep> Steps { get; }

    /// <exception cref="ArgumentException">A step is unknown or has a bad parameter (see <see cref="StepFactory.Create"/>).</exception>
    public static ImagePipeline From(IEnumerable<StepSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(specs);
        return new ImagePipeline([.. specs.Select(StepFactory.Create)]);
    }

    /// <summary>Runs every step in order and keeps the image after each one.</summary>
    /// <exception cref="ArgumentException"><paramref name="png"/> is not an image.</exception>
    public PipelineResult Run(ReadOnlyMemory<byte> png)
    {
        var current = SKBitmap.Decode(png.ToArray()) ?? throw new ArgumentException("The screenshot is not a readable image.", nameof(png));
        try
        {
            var stages = new List<StageImage> { Stage(PipelineResult.OriginalStage, new Dictionary<string, string>(), current) };
            var map = PixelMap.Identity;
            foreach (var step in Steps)
            {
                var output = step.Apply(current);
                current.Dispose();
                current = output.Image;
                map = map.Then(output.Transform);
                stages.Add(Stage(step.Name, step.Parameters, current));
            }

            return new PipelineResult(stages, map);
        }
        finally
        {
            current.Dispose();
        }
    }

    private static StageImage Stage(string name, IReadOnlyDictionary<string, string> parameters, SKBitmap image)
    {
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new StageImage(name, parameters, data.ToArray(), image.Width, image.Height);
    }
}

/// <summary>The image after one step.</summary>
public sealed record StageImage(string Name, IReadOnlyDictionary<string, string> Parameters, byte[] Png, int Width, int Height);

/// <param name="Stages">The original first, then one per step, in order.</param>
/// <param name="Map">From the original screenshot to <see cref="Final"/>.</param>
public sealed record PipelineResult(IReadOnlyList<StageImage> Stages, PixelMap Map)
{
    public const string OriginalStage = "original";

    /// <summary>The image after the last step.</summary>
    public StageImage Final => Stages[^1];
}
