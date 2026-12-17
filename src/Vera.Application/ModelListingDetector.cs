using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Marks what a model lists as listed by a model (<see cref="ModelListedElements"/>), for a window that would be read with OCR but can't be,
/// so a list that came back empty is a failed reading, not a window without text.
/// </summary>
internal sealed class ModelListingDetector(IElementDetector model) : IElementDetector
{
    public async Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
    {
        var listed = await model.DetectAsync(screenshotPng, windowTitle, ct).ConfigureAwait(false);
        return listed as ModelListedElements ?? new ModelListedElements(listed);
    }
}
