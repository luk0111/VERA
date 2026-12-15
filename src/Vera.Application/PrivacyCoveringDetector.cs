using Vera.Core;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Covers what the tester ticked on the picture computer vision sends to find the buttons (#31), for a model that doesn't run on this computer.
/// Nothing is known about the screen yet, so it goes by the text read on the picture and the faces and codes found on it. The frame the detector saves is the covered one.
/// Limit: what is typed in fields can't be told apart here (<see cref="CoverKinds.Typed"/>); it is covered on every later picture of the screen, once the fields are found.
/// </summary>
internal sealed class PrivacyCoveringDetector(IElementDetector inner, PrivacyChoice choice, CoverTools tools) : IElementDetector
{
    /// <exception cref="PrivacyCheckUnavailableException">Private text must be covered, but the text can't be read: nothing is sent.</exception>
    public async Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
    {
        var covered = await ScreenPrivacy.CoverPictureAsync(screenshotPng, choice.Kinds, tools, ct).ConfigureAwait(false);
        return await inner.DetectAsync(covered, windowTitle, ct).ConfigureAwait(false);
    }
}
