using System.Runtime.InteropServices;

namespace Vera.Adapters.Mac;

/// <summary>
/// The apps a tester would see in the Dock, from NSWorkspace: apps with a normal window, whether it is on the screen or not
/// (hidden, minimized, on another desktop), and apps with no window open. System helpers such as AutoFill or Siri are not among them.
/// Needs no permission.
/// </summary>
internal static partial class MacDockApps
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    // NSApplicationActivationPolicyRegular: the app has a Dock icon and a menu bar.
    private const long Regular = 0;

    /// <returns>Each app's process id and name; null when macOS can't be asked, e.g. not on a Mac.</returns>
    public static Dictionary<int, string>? List()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        try
        {
            // AppKit must be loaded for NSWorkspace to exist in a console app.
            NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
            var pool = objc_autoreleasePoolPush();
            try
            {
                var workspace = Send(objc_getClass("NSWorkspace"), Selector("sharedWorkspace"));
                var running = Send(workspace, Selector("runningApplications"));
                var count = SendLong(running, Selector("count"));
                var apps = new Dictionary<int, string>();
                for (long i = 0; i < count; i++)
                {
                    var app = SendIndex(running, Selector("objectAtIndex:"), (nuint)i);
                    if (SendLong(app, Selector("activationPolicy")) != Regular)
                    {
                        continue;
                    }

                    var name = Send(app, Selector("localizedName"));
                    var text = name == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(name, Selector("UTF8String")));
                    apps[SendInt(app, Selector("processIdentifier"))] = MacRunningApps.CleanName(text ?? "");
                }

                return apps;
            }
            finally
            {
                objc_autoreleasePoolPop(pool);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static IntPtr Selector(string name) => sel_registerName(name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjC)]
    private static partial IntPtr objc_autoreleasePoolPush();

    [LibraryImport(ObjC)]
    private static partial void objc_autoreleasePoolPop(IntPtr pool);

    // One declaration per shape: on Apple silicon objc_msgSend must be called with the method's exact arguments and result.
    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial long SendLong(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial int SendInt(IntPtr receiver, IntPtr selector);
}
