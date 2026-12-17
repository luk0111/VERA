using Vera.Core;
using Vera.Input;
using Vera.Llm;
using Vera.Vision;
using Vera.Vision.Frames;

namespace Vera.Application;

/// <param name="FrameFolder">The saved frame; null when nothing was saved.</param>
/// <param name="Problem">Why nothing was saved, for the tester; null when it worked.</param>
public sealed record PreviewResult(string? FrameFolder, string? Problem);

/// <summary>
/// <c>/preview</c>: reads the app's window and saves the image the model would get, after the image steps and the marks, without calling the model (#104).
/// Look at it in Vera.Vision.Lab.
/// </summary>
/// <param name="maxElements">The default model's share of the elements, so the marks match what a model call would draw.</param>
/// <param name="front">Gives VERA's window the front back after the read; null leaves the app in front.</param>
/// <param name="trail">Keeps typed secrets hidden, as in what the model is sent.</param>
/// <param name="hideWords">For a model that doesn't run on this computer: the preview is covered like its pictures (#31). Null covers nothing.</param>
/// <param name="textReader">Reads the picture's text to find what to cover, as a model call does.</param>
/// <param name="mode">How the app is read: its list of elements, or the picture of the screen.</param>
/// <param name="privacy">What the tester ticked to cover for this app (#31).</param>
/// <param name="pictures">Finds faces, documents and codes to cover on the picture, on this computer.</param>
public sealed class VisionPreviewService(
    Func<AppTarget, IAppAdapter> newAdapter, ImagePipeline pipeline, IFrameSink frames, int maxElements, IFrontWindow? front = null, SecretTrail? trail = null,
    IReadOnlyCollection<string>? hideWords = null, ITextReader? textReader = null, InteractionMode mode = InteractionMode.UiTree, PrivacyChoice? privacy = null,
    IPictureFinder? pictures = null)
{
    internal const string SavingOff = "Saving frames is off (Vision:Frames:Save in appsettings).";
    internal const string NoElements = "VERA can't see any buttons or fields in this window. Is it minimized?";
    internal const string NoElementsSeen = "The model found no buttons or fields in this window's picture. Try /preview again, or another model.";

    private readonly SecretTrail _trail = trail ?? new SecretTrail();

    /// <param name="window">The picked window; 0 finds it by <paramref name="windowTitle"/>.</param>
    public Task<PreviewResult> PreviewAsync(int processId, string windowTitle, nint window, CancellationToken ct) =>
        FocusReturn.AroundAsync(front, () => ReadAndSaveAsync(processId, windowTitle, window, ct));

    private async Task<PreviewResult> ReadAndSaveAsync(int processId, string windowTitle, nint window, CancellationToken ct)
    {
        ScreenState screen;
        try
        {
            var target = new AppTarget(windowTitle, AppPlatform.Desktop, "", ProcessId: processId, Window: window, Mode: mode);
            var adapter = newAdapter(target);
            await using (adapter.ConfigureAwait(false))
            {
                await adapter.StartAsync(target, ct).ConfigureAwait(false);
                screen = _trail.Hide(processId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ScreenUnavailableException)
        {
            return new PreviewResult(null, e.Message);
        }

        if (screen.Elements.Count <= 1 || screen.ScreenshotPng.IsEmpty)
        {
            return new PreviewResult(null, mode == InteractionMode.Vision ? NoElementsSeen : NoElements);
        }

        // The same share and the same builder as a model call (ChatLlmClient), so the preview is what the model would get.
        // Covered before the share is taken, as in a model call.
        if (hideWords is not null)
        {
            try
            {
                screen = await ScreenPrivacy.CoverAsync(screen, privacy?.Kinds ?? CoverKinds.Default, new CoverTools(hideWords, textReader, pictures), ct).ConfigureAwait(false);
            }
            catch (PrivacyCheckUnavailableException e)
            {
                return new PreviewResult(null, e.Message);
            }
        }

        screen = screen with { Elements = [.. screen.Elements.Take(maxElements + 1)] };

        ModelImageResult image;
        try
        {
            image = ModelImage.Build(screen, pipeline);
        }
        catch (ArgumentException e)
        {
            return new PreviewResult(null, $"The screenshot couldn't be read: {e.Message}");
        }

        try
        {
            var folder = frames.Write(ModelImage.ToDraft(image, FrameSources.Preview, screen.WindowTitle));
            return folder is null ? new PreviewResult(null, SavingOff) : new PreviewResult(folder, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new PreviewResult(null, $"The preview couldn't be saved: {e.Message}");
        }
    }
}
