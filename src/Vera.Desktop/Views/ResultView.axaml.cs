using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Vera.Desktop.Views;

/// <summary>The steps and the picture are side by side in a wide window, one under the other in the small one beside the icon.</summary>
public partial class ResultView : UserControl
{
    private const double Wide = 640;

    // A long list scrolls on its own, so the picture under it stays near.
    private const double ShortList = 190;

    public ResultView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= Wide);
        Arrange(wide: true);
    }

    private void Arrange(bool wide)
    {
        Went.VerticalScrollBarVisibility = wide ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        Doing.ColumnDefinitions = ColumnDefinitions.Parse(wide ? "2*,20,3*" : "*");
        Doing.RowDefinitions = RowDefinitions.Parse(wide ? "*" : "Auto,12,Auto");
        StepList.MaxHeight = wide ? double.PositiveInfinity : ShortList;
        Grid.SetColumn(Saw, wide ? 2 : 0);
        Grid.SetRow(Saw, wide ? 0 : 2);
    }
}
