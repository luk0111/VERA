using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Vera.Desktop.Views;

public partial class UnderstoodView : UserControl
{
    public UnderstoodView()
    {
        InitializeComponent();
        AddHandler(PointerPressedEvent, OncePerDoubleClick, RoutingStrategies.Tunnel);
    }

    // Leaving a condition out moves the next one under the pointer, so the second press of a double click would leave that out too.
    private void OncePerDoubleClick(object? sender, PointerPressedEventArgs e) =>
        e.Handled |= e.ClickCount > 1 && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null;
}
