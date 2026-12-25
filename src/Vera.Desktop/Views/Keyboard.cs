using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Vera.Desktop.Views;

/// <summary>For a button that takes its row away, or has it made anew: the keyboard would be nowhere then.</summary>
internal static class Keyboard
{
    /// <summary>Pressed with the keyboard. A click with the mouse shows no ring, and puts the keyboard nowhere.</summary>
    public static bool Pressed(object? button) => (button as Control)?.Classes.Contains(":focus-visible") == true;

    /// <summary>Once the page is laid out anew.</summary>
    public static void GoesTo(Control page, Func<Control?> next) => Dispatcher.UIThread.Post(
        () =>
        {
            page.UpdateLayout();
            next()?.Focus(NavigationMethod.Tab);
        },
        DispatcherPriority.Background);
}
