using System.Runtime.InteropServices;

namespace Vera.Adapters.Mac;

/// <summary>Calls to Apple's Objective-C frameworks, for what VERA does with Vision: reading text (<see cref="MacTextReader"/>) and finding pictures (<see cref="MacPictureFinder"/>).</summary>
internal static partial class ObjC
{
    private const string ObjCLibrary = "/usr/lib/libobjc.A.dylib";
    private const string VisionFramework = "/System/Library/Frameworks/Vision.framework/Vision";

    // Vision registers its Objective-C classes when it is loaded; a .NET process doesn't load it on its own.
    private static readonly Lazy<bool> Vision = new(() => NativeLibrary.TryLoad(VisionFramework, out _));

    public static bool VisionLoaded => Vision.Value;

    /// <summary>A <c>VNImageRequestHandler</c> for the picture. The caller releases it, and has an autorelease pool open.</summary>
    public static unsafe IntPtr NewImageHandler(ReadOnlyMemory<byte> png)
    {
        var bytes = png.ToArray();
        IntPtr data;
        fixed (byte* start = bytes)
        {
            // dataWithBytes copies, so the array may move once this returns.
            data = SendBytes(Class("NSData"), Sel("dataWithBytes:length:"), (IntPtr)start, bytes.Length);
        }

        return Send(Send(Class("VNImageRequestHandler"), Sel("alloc")), Sel("initWithData:options:"), data, Send(Class("NSDictionary"), Sel("dictionary")));
    }

    // On Intel Macs a struct this size comes back through a hidden pointer (objc_msgSend_stret); on Apple silicon in registers.
    public static CGRect BoundingBox(IntPtr observation)
    {
        if (RuntimeInformation.ProcessArchitecture == Architecture.X64)
        {
            SendRectStret(out var rect, observation, Sel("boundingBox"));
            return rect;
        }

        return SendRect(observation, Sel("boundingBox"));
    }

    public static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero)
        {
            SendVoid(obj, Sel("release"));
        }
    }

    public static IntPtr Class(string name) => objc_getClass(name);

    public static IntPtr Sel(string name) => sel_registerName(name);

    [StructLayout(LayoutKind.Sequential)]
    public readonly record struct NSRange(nuint Location, nuint Length);

    [StructLayout(LayoutKind.Sequential)]
    public struct CGRect
    {
        public double X;
        public double Y;
        public double Width;
        public double Height;
    }

    [LibraryImport(ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjCLibrary, StringMarshalling = StringMarshalling.Utf8)]
    public static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjCLibrary)]
    public static partial IntPtr objc_autoreleasePoolPush();

    [LibraryImport(ObjCLibrary)]
    public static partial void objc_autoreleasePoolPop(IntPtr pool);

    // objc_msgSend has no fixed signature: each shape of call needs its own declaration.
    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial IntPtr SendBytes(IntPtr receiver, IntPtr selector, IntPtr bytes, long length);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial IntPtr SendIndex(IntPtr receiver, IntPtr selector, nint index);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial nint SendCount(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial void SendVoid(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial void SendSetNumber(IntPtr receiver, IntPtr selector, nint value);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial void SendSetFlag(IntPtr receiver, IntPtr selector, byte value);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial byte SendIsKind(IntPtr receiver, IntPtr selector, IntPtr type);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial byte SendPerform(IntPtr receiver, IntPtr selector, IntPtr requests, IntPtr error);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial float SendConfidence(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial CGRect SendRect(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend")]
    public static partial IntPtr SendRange(IntPtr receiver, IntPtr selector, NSRange range, IntPtr error);

    [LibraryImport(ObjCLibrary, EntryPoint = "objc_msgSend_stret")]
    public static partial void SendRectStret(out CGRect rect, IntPtr receiver, IntPtr selector);
}
