using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

public partial class SavedTestsView : UserControl
{
    private const double Wide = 640;

    // The last button was pressed with the keyboard, so the keyboard goes on from it.
    private bool _keys;

    public SavedTestsView()
    {
        InitializeComponent();
        DoubleClick.PressesOnceIn(List);
        List.ContainerPrepared += (_, e) => TabAt(e.Container, e.Index);
        List.ContainerIndexChanged += (_, e) => TabAt(e.Container, e.NewIndex);
        // The panel keeps this row when it makes the others anew, so the keyboard isn't lost on the way up a long list.
        List.AddHandler(GotFocusEvent, (_, e) => KeyboardNavigation.SetTabOnceActiveElement(List, List.ContainerFromItem((e.Source as Control)?.DataContext!)));
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < Wide);
    }

    // Tab goes by when a row was made, which is not by where it is once rows are made as they come into view.
    private static void TabAt(Control row, int index)
    {
        KeyboardNavigation.SetTabNavigation(row, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(row, index);
    }

    // The page and its view are made together, and go together.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SavedTestsViewModel page)
        {
            page.CameBack += (_, row) => GoTo(row, b => b.Classes.Contains("tile"));
            page.NameAsked += (_, row) => GoTo(row, b => b.Name == "Rename");
        }
    }

    private void Pressed(object? sender, RoutedEventArgs e) => _keys = Keyboard.Pressed(sender);

    private void AfterDelete(object? sender, RoutedEventArgs e)
    {
        if (Keyboard.Pressed(sender))
        {
            Keyboard.GoesTo(this, () => UndoButton);
        }
    }

    // To a button of the row, and to the search when the row isn't found any more.
    private void GoTo(SavedRow? row, Func<Button, bool> which)
    {
        if (_keys)
        {
            Keyboard.GoesTo(this, () => row is null ? SearchBox : ButtonOf(row, which));
        }
    }

    // Its row may not be made yet.
    private Button? ButtonOf(SavedRow row, Func<Button, bool> which)
    {
        List.ScrollIntoView(row);
        UpdateLayout();
        return List.ContainerFromItem(row)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(which);
    }
}
