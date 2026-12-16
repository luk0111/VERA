#if WINDOWS
using Vera.Adapters.Desktop;
#else
using Vera.Adapters.Mac;
#endif

namespace Vera.Desktop.Services;

/// <summary>What the computer has to do for <see cref="Views.FloatingRunWindow"/>. Called on the window's thread; a handle of 0 (tests) does nothing.</summary>
internal static class FloatingNative
{
    /// <summary>Before the window is made.</summary>
    public static void Begin()
    {
#if !WINDOWS
        if (OperatingSystem.IsMacOS() && IsReal)
        {
            MacFloatingWindow.Begin();
        }
#endif
    }

    /// <summary>After it is closed.</summary>
    public static void End()
    {
#if !WINDOWS
        if (OperatingSystem.IsMacOS() && IsReal)
        {
            MacFloatingWindow.End();
        }
#endif
    }

    public static void KeepOnTop(nint window)
    {
#if !WINDOWS
        if (OperatingSystem.IsMacOS() && IsReal)
        {
            MacFloatingWindow.KeepOnTop(window);
        }
#endif
    }

    public static void LetClicksThrough(nint window, bool on)
    {
        if (!IsReal || window == 0)
        {
            return;
        }

#if WINDOWS
        WindowsFloatingWindow.LetClicksThrough(window, on);
#else
        if (OperatingSystem.IsMacOS())
        {
            MacFloatingWindow.LetClicksThrough(window, on);
        }
#endif
    }

    public static void LeaveOut(nint window, bool on)
    {
        if (!IsReal || window == 0)
        {
            return;
        }

#if WINDOWS
        WindowsFloatingWindow.LeaveOut(window, on);
#else
        if (OperatingSystem.IsMacOS())
        {
            MacFloatingWindow.LeaveOut(window, on);
        }
#endif
    }

    // Tests draw windows that aren't on any screen.
    private static bool IsReal => Avalonia.Application.Current?.ApplicationLifetime is not null;
}
