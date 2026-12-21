using Avalonia.Controls;

namespace Vera.Desktop.Views;

public partial class PastTestsView : UserControl
{
    private const double Wide = 640;

    public PastTestsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < Wide);
    }
}
