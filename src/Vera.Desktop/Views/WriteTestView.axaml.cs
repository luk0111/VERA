using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Vera.Application;

namespace Vera.Desktop.Views;

public partial class WriteTestView : UserControl
{
    public WriteTestView()
    {
        InitializeComponent();
        // A new list arrives with every line. It is scrolled to once it is laid out.
        Said.DataContextChanged += (_, _) => Dispatcher.UIThread.Post(ShowNewest, DispatcherPriority.Background);
    }

    // The end of the page, with the text box and the button, but never so far that the newest line is above it.
    private void ShowNewest()
    {
        if (Said.DataContext is not IReadOnlyList<TalkLine> { Count: > 0 } lines)
        {
            return;
        }

        UpdateLayout();
        Scroll.ScrollToEnd();
        UpdateLayout();
        Said.GetVisualDescendants().OfType<Border>().LastOrDefault(b => ReferenceEquals(b.DataContext, lines[^1]) && b.Classes.Contains("talk"))?.BringIntoView();
    }
}
