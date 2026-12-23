using Avalonia.Controls;

namespace Vera.Desktop.Views;

public partial class SavedTestsView : UserControl
{
    private const double Wide = 640;

    public SavedTestsView()
    {
        InitializeComponent();
        DoubleClick.PressesOnceIn(List);
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < Wide);
    }
}
