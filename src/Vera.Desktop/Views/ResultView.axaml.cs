using Avalonia.Controls;
using Avalonia.Controls.Primitives;

using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>
/// The steps and the picture are side by side in a wide window, one under the other in the small one beside the icon.
/// With what VERA understood above them everything scrolls together, and the steps with their picture still fit in what is seen at once.
/// </summary>
public partial class ResultView : UserControl
{
    private const double Wide = 640;

    // A long list scrolls on its own, so the picture under it stays near.
    private const double ShortList = 190;

    public ResultView()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Arrange();
        StepList.AddHandler(RequestBringIntoViewEvent, StayAtTheTop);
        DataContextChanged += (_, _) => Arrange();
        Went.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    // The list shows the step picked for the tester. That scrolls the list, but with what VERA understood above it not the page:
    // it opens at the top, and follows only the tester's own moves.
    private void StayAtTheTop(object? sender, RequestBringIntoViewEventArgs e) =>
        e.Handled |= HasSheet && e.TargetObject != StepList && !StepList.IsKeyboardFocusWithin;

    private bool HasSheet => DataContext is ResultViewModel { Understood: not null };

    private void Arrange()
    {
        var wide = Bounds.Width is 0 or >= Wide;
        var scrolls = !wide || HasSheet;
        Went.VerticalScrollBarVisibility = scrolls ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        Doing.MaxHeight = wide && scrolls ? Math.Max(ShortList, Went.Bounds.Height) : double.PositiveInfinity;
        Doing.ColumnDefinitions = ColumnDefinitions.Parse(wide ? "2*,20,3*" : "*");
        Doing.RowDefinitions = RowDefinitions.Parse(wide ? "*" : "Auto,12,Auto");
        StepList.MaxHeight = wide ? double.PositiveInfinity : ShortList;
        Grid.SetColumn(Saw, wide ? 2 : 0);
        Grid.SetRow(Saw, wide ? 0 : 2);
    }
}
