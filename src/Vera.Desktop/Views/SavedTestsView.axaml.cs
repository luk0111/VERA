using Avalonia.Controls;
using Avalonia.Interactivity;

using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

public partial class SavedTestsView : UserControl
{
    private readonly TestList _list;

    public SavedTestsView()
    {
        InitializeComponent();
        _list = new TestList(this, List, SearchBox, Bar, () => (DataContext as SavedTestsViewModel)?.Rows ?? [], "SavedtestsItem");
    }

    // The page and its view are made together, and go together.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is SavedTestsViewModel page)
        {
            page.CameBack += (_, row) => _list.GoTo(row);
            page.NameAsked += (_, row) => _list.GoTo(row, b => b.Name == "Rename");
            page.Stayed += (_, _) => _list.GoTo(RunPicked);
        }
    }

    private void Pressed(object? sender, RoutedEventArgs e) => _list.Pressed(sender);

    private void AfterDelete(object? sender, RoutedEventArgs e) => _list.AfterDelete(sender);

    private void AfterMore(object? sender, RoutedEventArgs e) => _list.AfterMore(sender);
}
