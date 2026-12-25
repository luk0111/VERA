using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A page that has something to finish when the tester goes to another one, or VERA closes.</summary>
internal interface ILeavablePage
{
    void Left();
}

/// <summary>What was deleted on a page and can still come back: the file goes only when the page is left.</summary>
/// <param name="delete">Deletes for good. A file problem leaves the item where it was.</param>
/// <param name="back">Called with what Undo brought back; it isn't deleted any more then.</param>
internal sealed class Deleted<T>(Action<T> delete, Action<T>? back = null) : ObservableObject
    where T : class
{
    private readonly Stack<(T Item, string Key, string Name)> _items = new();

    /// <summary>Says what Undo brings back; null when there is nothing.</summary>
    public string? Text => _items.TryPeek(out var last) ? $"“{Words.Short(last.Name)}” deleted." : null;

    /// <summary>Brings back one, the last one first.</summary>
    public Command UndoCommand => field ??= new Command(Undo);

    /// <param name="key">The one given to <see cref="Add"/>: an item read from its file again is another object.</param>
    public bool Has(string key) => _items.Any(i => i.Key == key);

    public void Add(T item, string key, string name)
    {
        _items.Push((item, key, name));
        Raise(nameof(Text));
    }

    /// <summary>Deletes them for good; nothing comes back after this.</summary>
    public void Finish()
    {
        while (_items.TryPop(out var last))
        {
            try
            {
                delete(last.Item);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // It is on the page again the next time.
            }
        }

        Raise(nameof(Text));
    }

    private void Undo()
    {
        if (_items.TryPop(out var last))
        {
            back?.Invoke(last.Item);
            Raise(nameof(Text));
        }
    }
}
