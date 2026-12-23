using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Vera.Desktop.Views;

/// <summary>
/// What the pages with a list of tests share: a narrow window, a double click, and where the keyboard goes after a button that takes its row away or has
/// the page made anew.
/// </summary>
internal sealed class TestList
{
    private const double Wide = 640;

    private readonly UserControl _page;
    private readonly ItemsControl _list;
    private readonly TextBox _search;
    private readonly DeletedBar _deleted;
    private readonly Func<IReadOnlyList<object>> _rows;
    private readonly string _menuItem;

    // The last button was pressed with the keyboard, so the keyboard goes on from it.
    private bool _keys;

    /// <param name="rows">Those the page shows now.</param>
    /// <param name="menuItem">The name of the page's button in the menu.</param>
    public TestList(UserControl page, ItemsControl list, TextBox search, DeletedBar deleted, Func<IReadOnlyList<object>> rows, string menuItem)
    {
        (_page, _list, _search, _deleted, _rows, _menuItem) = (page, list, search, deleted, rows, menuItem);
        DoubleClick.PressesOnceIn(list);
        page.SizeChanged += (_, e) => page.Classes.Set("narrow", e.NewSize.Width < Wide);
        deleted.Undo.Click += (sender, _) => Pressed(sender);
    }

    /// <summary>For a button whose press is followed up by <see cref="GoTo"/>.</summary>
    public void Pressed(object? sender) => _keys = Keyboard.Pressed(sender);

    public void AfterDelete(object? sender)
    {
        if (Keyboard.Pressed(sender))
        {
            Keyboard.GoesTo(_page, () => _deleted.Undo);
        }
    }

    public void AfterMore(object? sender)
    {
        // Runs before the command: the first new row is the one after those shown now.
        if (Keyboard.Pressed(sender))
        {
            var first = _rows().Count;
            Keyboard.GoesTo(_page, () => _rows().ElementAtOrDefault(first) is { } row ? ButtonOf(row, IsTile) : null);
        }
    }

    /// <summary>To a button of the row; without one to the search, and without that to the first row or the menu.</summary>
    /// <param name="which">Null for the row's tile.</param>
    public void GoTo(object? row, Func<Button, bool>? which = null)
    {
        if (_keys)
        {
            Keyboard.GoesTo(_page, () => row is not null ? ButtonOf(row, which ?? IsTile) : _search.IsEffectivelyVisible ? _search : FirstRowOrMenu());
        }
    }

    /// <summary>To a button of the page itself.</summary>
    public void GoTo(Button button)
    {
        if (_keys)
        {
            Keyboard.GoesTo(_page, () => button);
        }
    }

    private static bool IsTile(Button button) => button.Classes.Contains("tile");

    private Button? FirstRowOrMenu() => _rows() is [var first, ..]
        ? ButtonOf(first, IsTile)
        : TopLevel.GetTopLevel(_page)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == _menuItem);

    private Button? ButtonOf(object row, Func<Button, bool> which) => _list.ContainerFromItem(row)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(which);
}
