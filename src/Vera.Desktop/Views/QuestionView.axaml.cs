using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Vera.Desktop.Views;

/// <summary>A question over everything else in the window. It can be answered with the keyboard at once.</summary>
public partial class QuestionView : UserControl
{
    public QuestionView() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
        {
            Dispatcher.UIThread.Post(() => NoButton.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
        }
    }
}
