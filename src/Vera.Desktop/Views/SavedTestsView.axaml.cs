using Avalonia.Controls;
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
        SizeChanged += (_, e) => Classes.Set("narrow", e.NewSize.Width < Wide);
    }

    // The page and its view are made together, and go together.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SavedTestsViewModel page)
        {
            page.CameBack += (_, row) => GoTo(row, IsTile);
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

    private void AfterMore(object? sender, RoutedEventArgs e)
    {
        // Runs before the command: the first new row is the one after those shown now.
        if (Keyboard.Pressed(sender) && DataContext is SavedTestsViewModel page)
        {
            var first = page.Rows.Count;
            Keyboard.GoesTo(this, () => ButtonOf(page.Rows[first], IsTile));
        }
    }

    // To a button of the row; without one to the search, and without that to the first row or the menu.
    private void GoTo(SavedRow? row, Func<Button, bool> which)
    {
        if (_keys)
        {
            Keyboard.GoesTo(this, () => row is not null ? ButtonOf(row, which) : SearchBox.IsVisible ? SearchBox : FirstRowOrMenu());
        }
    }

    private Button? FirstRowOrMenu() => DataContext is SavedTestsViewModel { Rows: [var first, ..] }
        ? ButtonOf(first, IsTile)
        : TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "SavedtestsItem");

    private static bool IsTile(Button button) => button.Classes.Contains("tile");

    private Button? ButtonOf(SavedRow row, Func<Button, bool> which) => List.ContainerFromItem(row)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(which);
}
