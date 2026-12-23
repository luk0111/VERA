using Avalonia.Input;

using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>The keys that press the buttons, and what their tips say.</summary>
internal static class Shortcuts
{
    public static string GoTip { get; } = Words.Keys("Enter");

    public static string SaveTip { get; } = Words.Keys("S");

    public static string NewTestTip { get; } = Words.Keys("N");

    public static string SearchTip { get; } = Words.Keys("F");

    /// <param name="command">Ctrl, or Cmd on a Mac. Nothing else may be held: AltGr is Ctrl with Alt, and types <c>ș</c> on some keyboards.</param>
    public static Shortcut? Find(Key key, KeyModifiers held, KeyModifiers command) => held != command ? null : key switch
    {
        Key.Enter => Shortcut.Go,
        Key.S => Shortcut.Save,
        Key.N => Shortcut.NewTest,
        Key.F => Shortcut.Search,
        _ => null,
    };
}
