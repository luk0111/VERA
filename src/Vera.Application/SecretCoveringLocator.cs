using Vera.Core;
using Vera.Reporting;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Paints over the app's fields a saved secret was typed into, and masks typed secrets in the window title, before the question "where is X?" goes to the locator,
/// like <see cref="SecretCoveringDetector"/> does for the detector. The field must still be where it was. A secret the app shows somewhere else (e.g. "Signed in as …")
/// is painted over too when the question carries what was read on the picture (<see cref="LocateQuestion.Shown"/>), as <see cref="SecretTrail.Hide"/> does.
/// </summary>
internal sealed class SecretCoveringLocator(IElementLocator inner, SecretTrail trail, int processId) : IElementLocator
{
    public Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        var shown = question.Shown?.Select(Masked).ToList();
        List<ScreenRect> cover = [.. trail.FieldsInWindow(processId)];
        if (shown is not null)
        {
            cover.AddRange(shown.Zip(question.Shown!).Where(p => p.First.Text != p.Second.Text).Select(p => p.Second.Bounds));
        }

        // The boxes are already in the picture's pixels, so the picture's own corner is the origin.
        var png = cover.Count > 0 && !question.ScreenshotPng.IsEmpty
            ? ElementHighlight.Cover(question.ScreenshotPng, new ScreenRect(0, 0, 0, 0), cover)
            : question.ScreenshotPng;
        return inner.LocateAsync(
            question with { ScreenshotPng = png, WindowTitle = trail.Mask(question.WindowTitle), Candidates = [.. question.Candidates.Select(Masked)], Shown = shown },
            ct);

        LocateCandidate Masked(LocateCandidate line) => line with { Text = trail.Mask(line.Text) };
    }
}
