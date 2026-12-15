using Vera.Core;

using static Vera.Adapters.Mac.ObjC;

namespace Vera.Adapters.Mac;

/// <summary>
/// Finds faces, documents and codes in a screenshot with Apple's Vision framework. Like <see cref="MacTextReader"/>, it runs on this Mac
/// and needs no permission, because it only looks at the picture it is given.
/// </summary>
public sealed class MacPictureFinder : IPictureFinder
{
    // The default is one; an app's window has panels too.
    private const int MaxRectangles = 30;

    public Task<IReadOnlyList<FoundPicture>> FindAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Finding faces and documents with Apple Vision only works on macOS.");
        }

        var (width, height) = MacTextReader.PngSize(png.Span);

        // Vision blocks while it looks, so it runs off the caller's thread.
        return Task.Run<IReadOnlyList<FoundPicture>>(() => Find(png, width, height), ct);
    }

    private static List<FoundPicture> Find(ReadOnlyMemory<byte> png, int width, int height)
    {
        if (!VisionLoaded)
        {
            throw new InvalidOperationException("macOS's picture recognition (Vision) could not be loaded.");
        }

        var pool = objc_autoreleasePoolPush();
        var handler = IntPtr.Zero;
        try
        {
            handler = NewImageHandler(png);
            var faces = Look("VNDetectFaceRectanglesRequest");
            var rectangles = faces.Count == 0 ? [] : Look("VNDetectRectanglesRequest", request => SendSetNumber(request, Sel("setMaximumObservations:"), MaxRectangles));
            return
            [
                .. faces.Select(f => new FoundPicture(PictureKind.Face, f)),
                .. Cards(rectangles, faces, width, height).Select(c => new FoundPicture(PictureKind.Document, c)),
                .. Look("VNDetectBarcodesRequest").Select(c => new FoundPicture(PictureKind.Code, c)),
            ];
        }
        finally
        {
            Release(handler);
            objc_autoreleasePoolPop(pool);
        }

        // Empty when this kind can't be looked for: the others still are.
        List<ScreenRect> Look(string name, Action<IntPtr>? set = null)
        {
            var request = Send(Send(Class(name), Sel("alloc")), Sel("init"));
            try
            {
                if (request == IntPtr.Zero)
                {
                    return [];
                }

                set?.Invoke(request);
                var requests = Send(Class("NSArray"), Sel("arrayWithObject:"), request);
                if (SendPerform(handler, Sel("performRequests:error:"), requests, IntPtr.Zero) == 0)
                {
                    return [];
                }

                var results = Send(request, Sel("results"));
                var count = results == IntPtr.Zero ? 0 : SendCount(results, Sel("count"));
                var boxes = new List<ScreenRect>();
                for (nint i = 0; i < count; i++)
                {
                    var box = BoundingBox(SendIndex(results, Sel("objectAtIndex:"), i));
                    boxes.Add(MacTextReader.ToPixels(box.X, box.Y, box.Width, box.Height, width, height));
                }

                return boxes;
            }
            finally
            {
                Release(request);
            }
        }
    }

    /// <summary>
    /// The rectangles that are an ID card or a passport page: in their proportions (a little tilted too), with a face inside, and not most of the window.
    /// Apple's own document detector is for photos of paper: on a screen it takes the app's white panel for one.
    /// </summary>
    internal static List<ScreenRect> Cards(IReadOnlyList<ScreenRect> rectangles, IReadOnlyList<ScreenRect> faces, int width, int height)
    {
        // An ID card is 1.59 times as wide as it is high, a passport page 1.42.
        const double narrowest = 1.3;
        const double widest = 1.7;
        return [.. rectangles.Where(r =>
            r.Height > 0 && (double)r.Width / r.Height is >= narrowest and <= widest
            && (long)r.Width * r.Height * 2 < (long)width * height
            && faces.Any(f => f.X >= r.X && f.Y >= r.Y && f.X + f.Width <= r.X + r.Width && f.Y + f.Height <= r.Y + r.Height))];
    }
}
