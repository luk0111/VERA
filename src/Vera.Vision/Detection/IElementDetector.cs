namespace Vera.Vision.Detection;

/// <summary>Finds the elements on a screenshot, for example by asking a model to look at it.</summary>
public interface IElementDetector
{
    /// <summary>The elements on the screenshot, with bounds in the screenshot's own pixels.</summary>
    Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct);
}
