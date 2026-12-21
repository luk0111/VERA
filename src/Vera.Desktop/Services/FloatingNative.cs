#if WINDOWS
using Vera.Adapters.Desktop;
#else
using Vera.Adapters.Mac;
#endif

namespace Vera.Desktop.Services;

/// <summary>What the computer has to do for <see cref="Views.FloatingWindow"/> and <see cref="Views.IconWindow"/>. Called on the window's thread; a handle of 0 (tests) does nothing.</summary>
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

    /// <summary>Above everything, also above VERA's other windows that stay on top.</summary>
    public static void KeepOnTop(nint window)
    {
#if WINDOWS
        if (IsReal && window != 0)
        {
            WindowsFloatingWindow.KeepOnTop(window);
        }
#else
        if (OperatingSystem.IsMacOS() && IsReal)
        {
            MacFloatingWindow.KeepOnTop(window);
        }
#endif
    }

    /// <summary>A click on the window leaves the app in front where it is. Only Windows needs telling.</summary>
    public static void NoFocus(nint window)
    {
#if WINDOWS
        if (IsReal && window != 0)
        {
            WindowsFloatingWindow.NoFocus(window);
        }
#endif
    }

    /// <summary>The window in front, for <see cref="BringBack"/>. Only Windows needs it; 0 elsewhere.</summary>
    public static nint Front()
    {
#if WINDOWS
        return IsReal ? WindowsFloatingWindow.Front() : 0;
#else
        return 0;
#endif
    }

    /// <summary>Puts a window in front again, while VERA is. 0 does nothing.</summary>
    public static void BringBack(nint window)
    {
#if WINDOWS
        if (IsReal && window != 0)
        {
            WindowsFloatingWindow.BringBack(window);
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
