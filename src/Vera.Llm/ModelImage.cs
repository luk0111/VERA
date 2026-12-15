using SkiaSharp;

using Vera.Core;
using Vera.Vision;
using Vera.Vision.Frames;

namespace Vera.Llm;

/// <summary>The image the model gets for a screen: the screenshot through the image chain, then the numbered marks.</summary>
/// <param name="Pipeline">The original and the image after each step.</param>
/// <param name="SentPng">The marked image: exactly what the model gets.</param>
/// <param name="Boundaries">The marked elements, in <paramref name="SentPng"/>'s pixels.</param>
/// <param name="BoundariesOrigin">One of <see cref="BoundaryOrigins"/>: the model when the elements were found in the picture, else the UI tree.</param>
public sealed record ModelImageResult(PipelineResult Pipeline, byte[] SentPng, IReadOnlyList<FrameBoundary> Boundaries, string BoundariesOrigin);

/// <summary>Builds what the model sees. Shared by model calls and <c>/preview</c>, so a preview is exactly what a call would send.</summary>
public static class ModelImage
{
    /// <param name="screen">Element 0 must be the window; the others are marked. Pass only the model's share of the elements.</param>
    /// <exception cref="ArgumentException">The first element is not the window, or the screenshot is not an image.</exception>
    public static ModelImageResult Build(ScreenState screen, ImagePipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(pipeline);
        SetOfMarks.CheckWindowFirst(screen.Elements);

        // Lines of text VERA read get no mark: the box and number would cover the words the model has to read.
        var marked = screen.Elements.Where(e => !TextLines.Is(e)).ToList();
        var result = pipeline.Run(screen.ScreenshotPng);
        byte[] sent;
        using (var final = SKBitmap.Decode(result.Final.Png))
        {
            sent = SetOfMarks.Draw(final, marked, result.Map);
        }

        var window = screen.Elements[0].Bounds;
        var boundaries = marked.Skip(1)
            .Select(e => new FrameBoundary(
                e.Id,
                e.Role,
                e.Name,
                result.Map.ToProcessed(new ScreenRect(e.Bounds.X - window.X, e.Bounds.Y - window.Y, e.Bounds.Width, e.Bounds.Height))))
            .ToList();
        var origin = screen.Elements.Skip(1).Any(e => e.Source == ElementSource.Vision) ? BoundaryOrigins.Model : BoundaryOrigins.UiTree;
        return new ModelImageResult(result, sent, boundaries, origin);
    }

    /// <param name="source">One of <see cref="FrameSources"/>.</param>
    public static FrameDraft ToDraft(ModelImageResult image, string source, string windowTitle)
    {
        ArgumentNullException.ThrowIfNull(image);
        return new FrameDraft(source, windowTitle, image.Pipeline.Stages, image.SentPng, image.Pipeline.Map.Total, image.BoundariesOrigin, image.Boundaries);
    }
}
