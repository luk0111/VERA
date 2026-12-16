using Avalonia.Controls;

namespace Vera.Desktop.Views;

/// <summary>The steps and the picture are side by side in a wide window, one under the other in the narrow one beside the app.</summary>
public partial class RunView : UserControl
{
    private const double Wide = 640;

    public RunView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= Wide);
        Arrange(wide: false);
    }

    private void Arrange(bool wide)
    {
        Doing.ColumnDefinitions = ColumnDefinitions.Parse(wide ? "2*,24,3*" : "*");
        Doing.RowDefinitions = RowDefinitions.Parse(wide ? "Auto" : "Auto,Auto");
        Grid.SetColumn(Sees, wide ? 2 : 0);
        Grid.SetRow(Sees, wide ? 0 : 1);
    }
}
