using Vera.Core;
using Vera.Reporting;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Paints over the app's fields a saved secret was typed into, and masks typed secrets in the window title, before both go to the detector, so neither the model
/// nor the frame the detector saves ever shows the typed value. <see cref="SecretTrail.Hide"/> runs only after the detector, too late for that.
/// Limit: a secret the app shows somewhere else (e.g. "Signed in as …") can't be found on the picture without reading its text (OCR),
/// so it isn't painted over; the field must also still be where it was, in a window of the same size and layout.
/// </summary>
internal sealed class SecretCoveringDetector(IElementDetector inner, SecretTrail trail, int processId) : IElementDetector
{
    public Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
    {
        var fields = trail.FieldsInWindow(processId);

        // The boxes are already in the picture's pixels, so the picture's own corner is the origin.
        var png = fields.Count > 0 && !screenshotPng.IsEmpty ? ElementHighlight.Cover(screenshotPng, new ScreenRect(0, 0, 0, 0), fields) : screenshotPng;
        return inner.DetectAsync(png, trail.Mask(windowTitle), ct);
    }
}
