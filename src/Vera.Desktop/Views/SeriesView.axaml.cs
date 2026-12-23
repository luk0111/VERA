using Avalonia.Controls;

namespace Vera.Desktop.Views;

public partial class SeriesView : UserControl
{
    private const double Wide = 640;

    public SeriesView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < Wide);
    }
}
