using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Covers what the tester ticked on the picture sent with "where is X?" (#31), for a model that doesn't run on this computer, like <see cref="PrivacyCoveringDetector"/>.
/// Only the picture is covered here: the candidates' text goes to the model as text, which the hosted model's chat client already hides personal data in.
/// </summary>
internal sealed class PrivacyCoveringLocator(IElementLocator inner, PrivacyChoice choice, CoverTools tools) : IElementLocator
{
    /// <exception cref="PrivacyCheckUnavailableException">Private text must be covered, but the text can't be read: nothing is sent.</exception>
    public async Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        var covered = await ScreenPrivacy.CoverPictureAsync(question.ScreenshotPng, choice.Kinds, tools, ct).ConfigureAwait(false);
        return await inner.LocateAsync(question with { ScreenshotPng = covered }, ct).ConfigureAwait(false);
    }
}
