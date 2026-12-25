using Avalonia.Controls;

namespace Vera.Desktop.Views;

public partial class UnderstoodView : UserControl
{
    public UnderstoodView()
    {
        InitializeComponent();
        DoubleClick.PressesOnceIn(this);
    }
}
