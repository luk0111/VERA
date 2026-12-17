using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Reads with OCR; when the system can't read text (<see cref="InvalidOperationException"/>, e.g. no OCR language on Windows), lists the elements with the model instead
/// and tells why, once.
/// </summary>
/// <param name="ocr">Reads with text recognition.</param>
/// <param name="model">Lists the elements with a model.</param>
/// <param name="tell">Says why OCR couldn't be used; called once per instance, with the reader's message.</param>
internal sealed class OcrUnavailableFallbackDetector(IElementDetector ocr, IElementDetector model, Action<string> tell) : IElementDetector
{
    private int _told;

    public async Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
    {
        try
        {
            return await ocr.DetectAsync(screenshotPng, windowTitle, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException e)
        {
            if (Interlocked.Exchange(ref _told, 1) == 0)
            {
                tell(e.Message);
            }

            // Marked, so a model that found nothing isn't kept as a window without text.
            return new ModelListedElements(await model.DetectAsync(screenshotPng, windowTitle, ct).ConfigureAwait(false));
        }
    }
}
