using Vera.Core;
using Vera.Vision;
using Vera.Vision.Detection;
using Vera.Vision.Frames;

namespace Vera.Application;

/// <summary>
/// Reads a window with the system's own text recognition instead of asking a model: every line of text is an element with the role <see cref="VisionRoles.ReadText"/>.
/// Nothing is sent anywhere. Text of a window that involves a password is not listed, and text next to a login label or a code is hidden (<see cref="ScreenTextReading.Listable"/>).
/// An empty reading (a window with no text) is a valid answer. Boxes stay in the picture's pixels.
/// </summary>
/// <param name="reader">The system's text recognition.</param>
/// <param name="frames">Where the picture and the lines found are saved, for Vision Lab.</param>
internal sealed class OcrElementDetector(ITextReader reader, IFrameSink frames) : IElementDetector
{
    /// <exception cref="InvalidOperationException">The system can't read text, e.g. no OCR language is installed on Windows.</exception>
    public async Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
    {
        var read = await reader.ReadAsync(screenshotPng, ct).ConfigureAwait(false);
        var lines = read.Where(t => !string.IsNullOrWhiteSpace(t.Text)).Select(t => t.Trimmed()).ToList();
        // The words' places go with a line only while it says what was read: a value hidden next to a login label has other text.
        var found = ScreenTextReading.Listable(windowTitle, lines)
            .Select(t => new DetectedElement(VisionRoles.ReadText, t.Text, t.Bounds, lines.Any(l => l.Bounds == t.Bounds && l.Text == t.Text) ? t.Words : null))
            .ToList();

        Save(screenshotPng, windowTitle, found);
        return found;
    }

    private void Save(ReadOnlyMemory<byte> png, string windowTitle, List<DetectedElement> found)
    {
        try
        {
            var original = ImagePipeline.From([]).Run(png);
            var boundaries = found.Select((e, i) => new FrameBoundary(i + 1, e.Role, e.Name, e.Bounds)).ToList();
            frames.Write(new FrameDraft(FrameSources.Detection, windowTitle, original.Stages, original.Final.Png, original.Map.Total, BoundaryOrigins.Ocr, boundaries));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A frame is for looking at later; a full disk or a picture that can't be decoded must not stop the test.
        }
    }
}
