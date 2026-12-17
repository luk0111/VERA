using Avalonia.Controls;

namespace Vera.Desktop.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Start.Focus(); // Enter starts too.
    }
}
