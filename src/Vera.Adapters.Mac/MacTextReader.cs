using System.Buffers.Binary;
using System.Runtime.InteropServices;

using Vera.Core;

namespace Vera.Adapters.Mac;

/// <summary>
/// Reads the text in a screenshot with Apple's Vision framework (<c>VNRecognizeTextRequest</c>), the OCR built into macOS.
/// It runs on this Mac and needs no permission, because it only looks at the picture it is given.
/// </summary>
public sealed partial class MacTextReader : ITextReader
{
    private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string VisionFramework = "/System/Library/Frameworks/Vision.framework/Vision";

    /// <summary><c>VNRequestTextRecognitionLevelAccurate</c>: slower than "fast", but it reads small and mixed text well.</summary>
    private const nint RecognitionLevelAccurate = 0;

    // Vision registers its Objective-C classes when it is loaded; a .NET process doesn't load it on its own.
    private static readonly Lazy<bool> VisionLoaded = new(() => NativeLibrary.TryLoad(VisionFramework, out _));

    public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("Reading text with Apple Vision only works on macOS.");
        }

        var (width, height) = PngSize(png.Span);

        // Vision blocks while it reads, so it runs off the caller's thread.
        return Task.Run(() => Read(png, width, height), ct);
    }

    /// <summary>Vision gives positions as fractions of the picture, measured from its bottom-left corner; VERA uses pixels from the top-left.</summary>
    internal static ScreenRect ToPixels(double x, double y, double w, double h, int width, int height) => new(
        (int)Math.Round(x * width),
        (int)Math.Round((1 - y - h) * height),
        (int)Math.Round(w * width),
        (int)Math.Round(h * height));

    /// <summary>A PNG's size is in its first chunk (IHDR): width at byte 16, height at byte 20, both big-endian.</summary>
    /// <exception cref="ArgumentException">The bytes are not a PNG.</exception>
    internal static (int Width, int Height) PngSize(ReadOnlySpan<byte> png)
    {
        ReadOnlySpan<byte> signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 24 || !png[..8].SequenceEqual(signature))
        {
            throw new ArgumentException("The screenshot is not a PNG.", nameof(png));
        }

        return (BinaryPrimitives.ReadInt32BigEndian(png[16..20]), BinaryPrimitives.ReadInt32BigEndian(png[20..24]));
    }

    private static unsafe IReadOnlyList<ScreenText> Read(ReadOnlyMemory<byte> png, int width, int height)
    {
        if (!VisionLoaded.Value)
        {
            throw new InvalidOperationException("macOS's text recognition (Vision) could not be loaded.");
        }

        // Objects Vision hands back are autoreleased; the pool frees them when this read is done.
        var pool = objc_autoreleasePoolPush();
        var handler = IntPtr.Zero;
        var request = IntPtr.Zero;
        try
        {
            var bytes = png.ToArray();
            IntPtr data;
            fixed (byte* start = bytes)
            {
                // dataWithBytes copies, so the array may move once this returns.
                data = SendBytes(Class("NSData"), Sel("dataWithBytes:length:"), (IntPtr)start, bytes.Length);
            }

            handler = Send(Send(Class("VNImageRequestHandler"), Sel("alloc")), Sel("initWithData:options:"), data, Send(Class("NSDictionary"), Sel("dictionary")));
            request = Send(Send(Class("VNRecognizeTextRequest"), Sel("alloc")), Sel("init"));
            SendSetNumber(request, Sel("setRecognitionLevel:"), RecognitionLevelAccurate);
            SendSetFlag(request, Sel("setUsesLanguageCorrection:"), 1);

            var requests = Send(Class("NSArray"), Sel("arrayWithObject:"), request);
            if (SendPerform(handler, Sel("performRequests:error:"), requests, IntPtr.Zero) == 0)
            {
                throw new InvalidOperationException("macOS could not read the text in the screenshot.");
            }

            var lines = new List<ScreenText>();
            var results = Send(request, Sel("results"));
            var count = results == IntPtr.Zero ? 0 : SendCount(results, Sel("count"));
            for (nint i = 0; i < count; i++)
            {
                var observation = SendIndex(results, Sel("objectAtIndex:"), i);
                var candidates = SendIndex(observation, Sel("topCandidates:"), 1);
                if (candidates == IntPtr.Zero || SendCount(candidates, Sel("count")) == 0)
                {
                    continue;
                }

                var best = SendIndex(candidates, Sel("objectAtIndex:"), 0);
                var text = Marshal.PtrToStringUTF8(Send(Send(best, Sel("string")), Sel("UTF8String")));
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var box = BoundingBox(observation);
                lines.Add(new ScreenText(
                    text, ToPixels(box.X, box.Y, box.Width, box.Height, width, height), SendConfidence(observation, Sel("confidence")), Words(best, text, width, height)));
            }

            // Top to bottom, then left to right, as a person reads.
            return [.. lines.OrderBy(l => l.Bounds.Y).ThenBy(l => l.Bounds.X)];
        }
        finally
        {
            Release(handler);
            Release(request);
            objc_autoreleasePoolPop(pool);
        }
    }

    /// <summary>Where each word is (#31), so a picture can cover one word instead of its line; null if Vision can't place one of them.</summary>
    private static List<TextPiece>? Words(IntPtr recognized, string text, int width, int height)
    {
        var words = new List<TextPiece>();
        foreach (var (start, length) in WordRanges(text))
        {
            // NSString counts UTF-16 units, as .NET strings do.
            var place = SendRange(recognized, Sel("boundingBoxForRange:error:"), new NSRange((nuint)start, (nuint)length), IntPtr.Zero);
            if (place == IntPtr.Zero)
            {
                return null;
            }

            var box = BoundingBox(place);
            words.Add(new TextPiece(start, length, ToPixels(box.X, box.Y, box.Width, box.Height, width, height)));
        }

        return words;
    }

    /// <summary>The words of a line: what is between spaces.</summary>
    internal static IEnumerable<(int Start, int Length)> WordRanges(string text)
    {
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var space = i == text.Length || char.IsWhiteSpace(text[i]);
            if (!space && start < 0)
            {
                start = i;
            }
            else if (space && start >= 0)
            {
                yield return (start, i - start);
                start = -1;
            }
        }
    }

    // On Intel Macs a struct this size comes back through a hidden pointer (objc_msgSend_stret); on Apple silicon in registers.
    private static CGRect BoundingBox(IntPtr observation)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            SendRectStret(out var rect, observation, Sel("boundingBox"));
            return rect;
        }

        return SendRect(observation, Sel("boundingBox"));
    }

    private static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero)
        {
            SendVoid(obj, Sel("release"));
        }
    }

    private static IntPtr Class(string name) => objc_getClass(name);

    private static IntPtr Sel(string name) => sel_registerName(name);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NSRange(nuint Location, nuint Length);

    [StructLayout(LayoutKind.Sequential)]
    private struct CGRect
    {
        public double X;
        public double Y;
        public double Width;
        public double Height;
    }

    [LibraryImport(ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjCLibrary)]
    private static partial IntPtr objc_autoreleasePoolPush();

    [LibraryImport(ObjCLibrary)]
    private static partial void objc_autoreleasePoolPop(IntPtr pool);

    // objc_msgSend has no fixed signature: each shape of call needs its own declaration.
    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendBytes(IntPtr receiver, IntPtr selector, IntPtr bytes, long length);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendIndex(IntPtr receiver, IntPtr selector, nint index);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial nint SendCount(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial void SendVoid(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial void SendSetNumber(IntPtr receiver, IntPtr selector, nint value);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial void SendSetFlag(IntPtr receiver, IntPtr selector, byte value);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial byte SendPerform(IntPtr receiver, IntPtr selector, IntPtr requests, IntPtr error);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial float SendConfidence(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial CGRect SendRect(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendRange(IntPtr receiver, IntPtr selector, NSRange range, IntPtr error);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
    private static partial void SendRectStret(out CGRect rect, IntPtr receiver, IntPtr selector);
}
