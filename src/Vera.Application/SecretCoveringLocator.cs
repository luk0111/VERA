using Vera.Core;
using Vera.Reporting;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Paints over the app's fields a saved secret was typed into, and masks typed secrets in the window title, before the question "where is X?" goes to the locator,
/// like <see cref="SecretCoveringDetector"/> does for the detector. Same limits: a secret shown somewhere else isn't found, and the field must still be where it was.
/// </summary>
internal sealed class SecretCoveringLocator(IElementLocator inner, SecretTrail trail, int processId) : IElementLocator
{
    public Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        var fields = trail.FieldsInWindow(processId);

        // The boxes are already in the picture's pixels, so the picture's own corner is the origin.
        var png = fields.Count > 0 && !question.ScreenshotPng.IsEmpty
            ? ElementHighlight.Cover(question.ScreenshotPng, new ScreenRect(0, 0, 0, 0), fields)
            : question.ScreenshotPng;
        return inner.LocateAsync(question with { ScreenshotPng = png, WindowTitle = trail.Mask(question.WindowTitle) }, ct);
    }
}
