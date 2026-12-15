using System.Runtime.InteropServices.WindowsRuntime;

using Vera.Core;

using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;
using Windows.Storage.Streams;

namespace Vera.Adapters.Desktop;

/// <summary>
/// Finds faces in a screenshot with Windows' own face detector. It runs on this PC.
/// Windows has none for ID cards or for codes in a picture, so those are not found here.
/// </summary>
public sealed class WindowsPictureFinder : IPictureFinder
{
    public async Task<IReadOnlyList<FoundPicture>> FindAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        if (!FaceDetector.IsSupported)
        {
            return [];
        }

        var detector = await FaceDetector.CreateAsync().AsTask(ct).ConfigureAwait(false);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(png.ToArray().AsBuffer()).AsTask(ct).ConfigureAwait(false);
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct).ConfigureAwait(false);
        using var colour = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied).AsTask(ct).ConfigureAwait(false);

        // The detector looks at greys only.
        using var grey = SoftwareBitmap.Convert(colour, BitmapPixelFormat.Gray8);
        var faces = await detector.DetectFacesAsync(grey).AsTask(ct).ConfigureAwait(false);
        return [.. faces.Select(f => new FoundPicture(
            PictureKind.Face, new ScreenRect((int)f.FaceBox.X, (int)f.FaceBox.Y, (int)f.FaceBox.Width, (int)f.FaceBox.Height)))];
    }
}
