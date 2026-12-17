using System.Runtime.InteropServices.WindowsRuntime;

using Vera.Core;

using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Vera.Adapters.Desktop;

/// <summary>
/// Reads the text in a screenshot with Windows.Media.Ocr, the OCR built into Windows 10 and 11.
/// It runs on this PC, in the languages installed for the user.
/// </summary>
public sealed class WindowsTextReader : ITextReader
{
    /// <exception cref="InvalidOperationException">No OCR language is installed for the user.</exception>
    public async Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("Windows can't read text: no OCR language is installed. Add one in Settings > Time & language > Language.");

        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.ToArray().AsBuffer()).AsTask(ct).ConfigureAwait(false);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct).ConfigureAwait(false);

        // Windows refuses a picture bigger than this, e.g. a window on a 4K screen: it is read smaller (#31).
        var scale = ReadSize.Scale((int)decoder.PixelWidth, (int)decoder.PixelHeight, (int)OcrEngine.MaxImageDimension);
        var transform = new BitmapTransform
        {
            ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)),
            ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)),
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)
            .AsTask(ct).ConfigureAwait(false);
        var result = await engine.RecognizeAsync(bitmap).AsTask(ct).ConfigureAwait(false);

        var lines = new List<ScreenText>();
        foreach (var line in result.Lines)
        {
            if (line.Words.Count == 0 || string.IsNullOrWhiteSpace(line.Text))
            {
                continue;
            }

            // Windows gives a box per word; the line's box is around all of them. It reports no confidence.
            var left = line.Words.Min(w => w.BoundingRect.X);
            var top = line.Words.Min(w => w.BoundingRect.Y);
            var right = line.Words.Max(w => w.BoundingRect.X + w.BoundingRect.Width);
            var bottom = line.Words.Max(w => w.BoundingRect.Y + w.BoundingRect.Height);
            var bounds = ReadSize.Back(left, top, right - left, bottom - top, scale);
            // Each word's place too, so a picture can cover one word instead of its line (#31).
            var words = TextPiece.Locate(line.Text, line.Words.Select(w => (w.Text, ReadSize.Back(
                w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height, scale))));
            lines.Add(new ScreenText(line.Text, bounds, 1, words));
        }

        // Top to bottom, then left to right, as a person reads.
        return [.. lines.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X)];
    }
}
