using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Vera.Desktop.Views;

/// <summary>For a list where a press takes a row away: the next one moves under the pointer, so the second press of a double click would take that one too.</summary>
internal static class DoubleClick
{
    /// <summary>A double click on a button in here counts as one press.</summary>
    public static void PressesOnceIn(Control list) => list.AddHandler(InputElement.PointerPressedEvent, SkipSecond, RoutingStrategies.Tunnel);

    private static void SkipSecond(object? sender, PointerPressedEventArgs e) =>
        e.Handled |= e.ClickCount > 1 && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
