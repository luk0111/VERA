using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

using Vera.Desktop.ViewModels;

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
            Dispatcher.UIThread.Post(FocusFirst, DispatcherPriority.Loaded);
        }
    }

    // The name to type over, else the safe answer.
    private void FocusFirst()
    {
        var question = (DataContext as AppViewModel)?.Question;
        if (question?.HasName == true)
        {
            NameBox.Focus(NavigationMethod.Tab);
            NameBox.SelectAll();
        }
        else
        {
            (question?.HasStay == true ? StayButton : NoButton).Focus(NavigationMethod.Tab);
        }
    }
}
