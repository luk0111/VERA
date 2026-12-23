using Avalonia.Controls;
using Avalonia.Interactivity;

using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

public partial class PastTestsView : UserControl
{
    private readonly TestList _list;

    public PastTestsView()
    {
        InitializeComponent();
        _list = new TestList(this, List, SearchBox, Bar, () => (DataContext as PastTestsViewModel)?.Past ?? [], "PasttestsItem");
    }

    // The page and its view are made together, and go together.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is PastTestsViewModel page)
        {
            page.CameBack += (_, row) => _list.GoTo(row);
            page.StarSet += (_, row) => _list.GoTo(row, b => b.Name == "Star");
            page.NameAsked += (_, row) => _list.GoTo(row, b => b.Name == "Rename");
            page.Stayed += (_, row) => _list.GoTo(row, b => b.Name == "Again");
            page.DeleteAllAsked += (_, deleted) =>
            {
                if (deleted)
                {
                    _list.GoTo(row: null);
                }
                else
                {
                    _list.GoTo(DeleteAll);
                }
            };
        }
    }

    private void Pressed(object? sender, RoutedEventArgs e) => _list.Pressed(sender);

    private void AfterDelete(object? sender, RoutedEventArgs e) => _list.AfterDelete(sender);

    private void AfterMore(object? sender, RoutedEventArgs e) => _list.AfterMore(sender);

    // The link goes with what it said.
    private void AfterShowAll(object? sender, RoutedEventArgs e)
    {
        _list.Pressed(sender);
        _list.GoTo(row: null);
    }
}
