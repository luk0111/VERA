using System.Collections.ObjectModel;

namespace Vera.Desktop.ViewModels;

/// <summary>The rows of a list of tests that are shown: the first of those found, and more on request.</summary>
/// <param name="found">Every row there is to show, in order.</param>
internal sealed class ShownRows<T>(Func<IEnumerable<T>> found)
    where T : class
{
    /// <summary>Rows are made this many at a time: hundreds at once hold up the window.</summary>
    private const int Some = 50;

    private ObservableCollection<T> _rows = [];
    private int _limit = Some;

    public IReadOnlyList<T> Rows => _rows;

    public bool HasMore => found().Skip(_rows.Count).Any();

    /// <summary>A new list of them, as many as were shown.</summary>
    public void Anew() => _rows = [.. found().Take(_limit)];

    /// <summary>For another search or filter.</summary>
    public void FromTheTop()
    {
        _limit = Some;
        Anew();
    }

    public void More()
    {
        _limit += Some;
        Fill();
    }

    // Row by row, not the list anew: the others stay where they are.
    public void Remove(T row)
    {
        _rows.Remove(row);
        Fill();
    }

    /// <summary>Puts a row that is found again in its place. False when it isn't among those shown.</summary>
    public bool Back(T row)
    {
        var at = found().ToList().IndexOf(row);
        if (at < 0 || at >= _limit)
        {
            return false;
        }

        _rows.Insert(at, row);
        if (_rows.Count > _limit)
        {
            _rows.RemoveAt(_limit);
        }

        return true;
    }

    private void Fill()
    {
        foreach (var row in found().Skip(_rows.Count).Take(_limit - _rows.Count))
        {
            _rows.Add(row);
        }
    }
}
