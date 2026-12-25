using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Vera.Adapters.Mac;

/// <summary>Calls into macOS frameworks. Objects returned by "Copy" and "Create" calls are owned by the caller and need <see cref="CFRelease"/>.</summary>
internal static partial class MacNative
{
    public const int AxSuccess = 0;
    public const int AxValueCgPoint = 1;
    public const int AxValueCgSize = 2;
    public const uint WindowListAll = 0;
    public const uint WindowListOnScreenOnly = 1;
    public const uint WindowListExcludeDesktopElements = 16;

    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ApplicationServicesLibrary = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string CarbonLibrary = "/System/Library/Frameworks/Carbon.framework/Carbon";
    private const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string AppKitLibrary = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string ImageIoLibrary = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
    private const int NumberSInt64 = 4;
    private const int NumberDouble = 13;

    private static readonly ConcurrentDictionary<string, IntPtr> Keys = new(StringComparer.Ordinal);

    /// <summary>A CGPoint or CGSize.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DoublePair
    {
        public double First;
        public double Second;
    }

    /// <summary>A CGRect.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Area
    {
        public double X;
        public double Y;
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CfRange
    {
        public nint Location;
        public nint Length;
    }

    /// <summary>A CFString for an attribute or dictionary key. Kept for the life of the process, so it is never released.</summary>
    public static IntPtr Key(string text) => Keys.GetOrAdd(text, static t => CFStringCreateWithCharacters(IntPtr.Zero, t, t.Length));

    /// <returns>The text, or null when <paramref name="value"/> is not a CFString.</returns>
    public static string? ReadString(IntPtr value)
    {
        if (value == IntPtr.Zero || CFGetTypeID(value) != CFStringGetTypeID())
        {
            return null;
        }

        var length = CFStringGetLength(value);
        if (length == 0)
        {
            return "";
        }

        var buffer = new ushort[length];
        CFStringGetCharacters(value, new CfRange { Location = 0, Length = length }, buffer);
        return new string(MemoryMarshal.Cast<ushort, char>(buffer));
    }

    public static long? ReadNumber(IntPtr value) =>
        value != IntPtr.Zero && CFGetTypeID(value) == CFNumberGetTypeID() && CFNumberGetValue(value, NumberSInt64, out var number) ? number : null;

    /// <summary>A number from the tester's global settings (<c>defaults read -g</c>), or null when it isn't set.</summary>
    public static double? ReadGlobalDouble(string key)
    {
        var library = NativeLibrary.Load(CoreFoundationLibrary);
        var anyApplication = Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCFPreferencesAnyApplication"));
        var value = CFPreferencesCopyAppValue(Key(key), anyApplication);
        try
        {
            return value != IntPtr.Zero && CFGetTypeID(value) == CFNumberGetTypeID() && CFNumberGetDouble(value, NumberDouble, out var number) ? number : null;
        }
        finally
        {
            if (value != IntPtr.Zero)
            {
                CFRelease(value);
            }
        }
    }

    public static bool? ReadBool(IntPtr value) =>
        value != IntPtr.Zero && CFGetTypeID(value) == CFBooleanGetTypeID() ? CFBooleanGetValue(value) : null;

    public static bool IsArray(IntPtr value) => value != IntPtr.Zero && CFGetTypeID(value) == CFArrayGetTypeID();

    /// <summary>The shared CFBoolean for true. It is not owned by the caller.</summary>
    public static IntPtr CfTrue()
    {
        var library = NativeLibrary.Load(CoreFoundationLibrary);
        return Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCFBooleanTrue"));
    }

    /// <summary>The shared CFBoolean for false. It is not owned by the caller.</summary>
    public static IntPtr CfFalse()
    {
        var library = NativeLibrary.Load(CoreFoundationLibrary);
        return Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCFBooleanFalse"));
    }

    /// <summary>Checks Accessibility access and, when it is missing, shows the macOS prompt that leads to System Settings.</summary>
    public static bool AccessibilityAllowedOrPrompt()
    {
        if (AXIsProcessTrusted())
        {
            return true;
        }

        var library = NativeLibrary.Load(CoreFoundationLibrary);
        var keyCallbacks = NativeLibrary.GetExport(library, "kCFTypeDictionaryKeyCallBacks");
        var valueCallbacks = NativeLibrary.GetExport(library, "kCFTypeDictionaryValueCallBacks");
        var options = CFDictionaryCreate(IntPtr.Zero, [Key("AXTrustedCheckOptionPrompt")], [CfTrue()], 1, keyCallbacks, valueCallbacks);
        try
        {
            return AXIsProcessTrustedWithOptions(options);
        }
        finally
        {
            CFRelease(options);
        }
    }

    [LibraryImport(AppKitLibrary)]
    public static partial void NSBeep();

    [LibraryImport(CoreFoundationLibrary)]
    public static partial void CFRelease(IntPtr value);

    /// <summary>Keeps an object alive after the array holding it is released.</summary>
    [LibraryImport(CoreFoundationLibrary)]
    public static partial IntPtr CFRetain(IntPtr value);

    [LibraryImport(CoreFoundationLibrary)]
    public static partial nint CFArrayGetCount(IntPtr array);

    [LibraryImport(CoreFoundationLibrary)]
    public static partial IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [LibraryImport(CoreFoundationLibrary)]
    public static partial IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial IntPtr AXUIElementCreateApplication(int processId);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);

    /// <summary>
    /// The window number of an Accessibility window, the same one the window list has. macOS has no public call for it; window managers have used this one for years.
    /// Throws <see cref="EntryPointNotFoundException"/> if it is ever removed.
    /// </summary>
    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int _AXUIElementGetWindow(IntPtr window, out uint number);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int AXUIElementPerformAction(IntPtr element, IntPtr action);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int AXUIElementSetMessagingTimeout(IntPtr element, float seconds);

    [LibraryImport(ApplicationServicesLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool AXValueGetValue(IntPtr value, int type, out DoublePair pair);

    [LibraryImport(CoreGraphicsLibrary)]
    public static partial IntPtr CGWindowListCopyWindowInfo(uint options, uint relativeToWindow);

    [LibraryImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGPreflightScreenCaptureAccess();

    [LibraryImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGRequestScreenCaptureAccess();

    /// <summary>
    /// A picture of the screen without what is above one window. Apple wants new apps to use ScreenCaptureKit instead, so it may be gone one day:
    /// null then, or when nothing can be captured. The area is in points.
    /// </summary>
    public static byte[]? PngBelow(uint window, double left, double top, double width, double height)
    {
        const uint OnScreenBelowWindow = 4;
        IntPtr image;
        try
        {
            image = CGWindowListCreateImage(new Area { X = left, Y = top, Width = width, Height = height }, OnScreenBelowWindow, window, 0);
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }

        if (image == IntPtr.Zero)
        {
            return null;
        }

        var data = CFDataCreateMutable(IntPtr.Zero, 0);
        var target = CGImageDestinationCreateWithData(data, Key("public.png"), 1, IntPtr.Zero);
        try
        {
            if (target == IntPtr.Zero)
            {
                return null;
            }

            CGImageDestinationAddImage(target, image, IntPtr.Zero);
            if (!CGImageDestinationFinalize(target))
            {
                return null;
            }

            var png = new byte[CFDataGetLength(data)];
            Marshal.Copy(CFDataGetBytePtr(data), png, 0, png.Length);
            return png;
        }
        finally
        {
            if (target != IntPtr.Zero)
            {
                CFRelease(target);
            }

            CFRelease(data);
            CFRelease(image);
        }
    }

    /// <summary>The run loop mode a recording runs in. Not owned by the caller.</summary>
    public static IntPtr RunLoopDefaultMode()
    {
        var library = NativeLibrary.Load(CoreFoundationLibrary);
        return Marshal.ReadIntPtr(NativeLibrary.GetExport(library, "kCFRunLoopDefaultMode"));
    }

    // Recording steps (#48): an event tap that only listens, run on its own run loop, and the element under the mouse.

    [LibraryImport(CoreGraphicsLibrary)]
    public static unsafe partial IntPtr CGEventTapCreate(
        uint tap, uint place, uint options, ulong eventsOfInterest, delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [LibraryImport(CoreGraphicsLibrary)]
    public static partial void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.U1)] bool enable);

    [LibraryImport(CoreGraphicsLibrary)]
    public static partial long CGEventGetIntegerValueField(IntPtr cgEvent, uint field);

    [LibraryImport(CoreGraphicsLibrary)]
    public static partial double CGEventGetDoubleValueField(IntPtr cgEvent, uint field);

    [LibraryImport(CoreGraphicsLibrary)]
    public static partial ulong CGEventGetFlags(IntPtr cgEvent);

    [LibraryImport(CoreGraphicsLibrary)]
    public static partial DoublePair CGEventGetLocation(IntPtr cgEvent);

    /// <summary>The characters the key types, with the keyboard layout and the modifiers held.</summary>
    [LibraryImport(CoreGraphicsLibrary)]
    public static unsafe partial void CGEventKeyboardGetUnicodeString(IntPtr cgEvent, nuint maxLength, out nuint length, char* text);

    /// <summary>Whether a password field has the keyboard: no other program gets the keys then.</summary>
    [LibraryImport(CarbonLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool IsSecureEventInputEnabled();

    [LibraryImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGPreflightListenEventAccess();

    [LibraryImport(CoreGraphicsLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool CGRequestListenEventAccess();

    [LibraryImport(CoreFoundationLibrary)]
    public static partial IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);

    [LibraryImport(CoreFoundationLibrary)]
    public static partial void CFMachPortInvalidate(IntPtr port);

    [LibraryImport(CoreFoundationLibrary)]
    public static partial IntPtr CFRunLoopGetCurrent();

    [LibraryImport(CoreFoundationLibrary)]
    public static partial void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [LibraryImport(CoreFoundationLibrary)]
    public static partial int CFRunLoopRunInMode(IntPtr mode, double seconds, [MarshalAs(UnmanagedType.U1)] bool returnAfterSourceHandled);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial IntPtr AXUIElementCreateSystemWide();

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int AXUIElementCopyElementAtPosition(IntPtr application, float x, float y, out IntPtr element);

    [LibraryImport(ApplicationServicesLibrary)]
    public static partial int AXUIElementGetPid(IntPtr element, out int processId);

    [LibraryImport(ApplicationServicesLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static partial bool AXIsProcessTrusted();

    [LibraryImport(ApplicationServicesLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool AXIsProcessTrustedWithOptions(IntPtr options);

    [LibraryImport(CoreGraphicsLibrary)]
    private static partial IntPtr CGWindowListCreateImage(Area area, uint options, uint window, uint imageOptions);

    [LibraryImport(ImageIoLibrary)]
    private static partial IntPtr CGImageDestinationCreateWithData(IntPtr data, IntPtr type, nuint count, IntPtr options);

    [LibraryImport(ImageIoLibrary)]
    private static partial void CGImageDestinationAddImage(IntPtr destination, IntPtr image, IntPtr properties);

    [LibraryImport(ImageIoLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool CGImageDestinationFinalize(IntPtr destination);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFDataCreateMutable(IntPtr allocator, nint capacity);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFDataGetLength(IntPtr data);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFDataGetBytePtr(IntPtr data);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFGetTypeID(IntPtr value);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFStringGetTypeID();

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFNumberGetTypeID();

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFBooleanGetTypeID();

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nuint CFArrayGetTypeID();

    [LibraryImport(CoreFoundationLibrary, StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CFStringCreateWithCharacters(IntPtr allocator, string text, nint length);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial nint CFStringGetLength(IntPtr text);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial void CFStringGetCharacters(IntPtr text, CfRange range, [Out] ushort[] buffer);

    [LibraryImport(CoreFoundationLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool CFNumberGetValue(IntPtr number, int type, out long value);

    [LibraryImport(CoreFoundationLibrary, EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool CFNumberGetDouble(IntPtr number, int type, out double value);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFPreferencesCopyAppValue(IntPtr key, IntPtr applicationId);

    [LibraryImport(CoreFoundationLibrary)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool CFBooleanGetValue(IntPtr value);

    [LibraryImport(CoreFoundationLibrary)]
    private static partial IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);
}
