using System.Collections.ObjectModel;

using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A test the tester kept, or the draft of one.</summary>
/// <param name="last">Its newest run; null when it never ran.</param>
public sealed class SavedRow(SavedTest test, PastTest? last, Func<SavedTest, Task> open, Func<SavedTest, Task> rename, Action<SavedRow> delete) : ObservableObject
{
    private bool _isPicked;

    public SavedTest Test { get; } = test;

    /// <summary>On one line. A draft has no name of its own.</summary>
    public string Name { get; } = (string.IsNullOrWhiteSpace(test.Name) ? AppViewModel.NameFor(test) : test.Name).ReplaceLineEndings(" ");

    public string Details { get; } = DetailsOf(test, last);

    public bool IsDraft => Test.IsDraft;

    /// <summary>Only what is finished can be picked, to run it with others.</summary>
    public bool CanPick => !IsDraft;

    public bool IsPicked
    {
        get => _isPicked;
        set => Set(ref _isPicked, value);
    }

    public Command OpenCommand => field ??= new Command(() => open(Test));

    public Command RenameCommand => field ??= new Command(() => rename(Test), () => !IsDraft);

    public Command DeleteCommand => field ??= new Command(() => delete(this));

    /// <summary>What the search looks in: the name, the task and the app.</summary>
    internal bool Matches(string search) => Words.Matches(search, [Name, Test.What, .. Test.Asked, Words.AppName(Test.App)]);

    private static string DetailsOf(SavedTest test, PastTest? last)
    {
        var app = Words.AppName(test.App);
        if (test.IsDraft)
        {
            return $"Not finished · {app} · {Words.When(test.When)}";
        }

        var steps = test.Steps.Count(s => !string.IsNullOrWhiteSpace(s)) switch
        {
            0 => "no steps yet",
            1 => "1 step",
            var count => $"{count} steps",
        };
        return $"{app} · {steps} · {(last is null ? "not run yet" : $"{EndingOf.Headline(EndingOf.Test(last))} {Words.When(last.When)}")}";
    }
}

/// <summary>The tests the tester kept: drafts first, then newest first.</summary>
public sealed class SavedTestsViewModel : ObservableObject, ILeavablePage, ISearchPage
{
    /// <summary>As many as are found without a search.</summary>
    private const int Few = 5;

    private readonly AppViewModel _app;
    private readonly Deleted<SavedTest> _deleted;

    // Also those that are deleted or that the search doesn't find.
    private IReadOnlyList<SavedRow> _all = [];
    private ObservableCollection<SavedRow> _rows = [];
    private string _search = "";
    private bool _isSearchAsked;
    private string? _notice;

    public SavedTestsViewModel(AppViewModel app)
    {
        _app = app;
        _deleted = new Deleted<SavedTest>(DeleteForGood, Back);
        _deleted.PropertyChanged += (_, _) => Raise(nameof(DeletedText));
        Load();
    }

    /// <summary>Undo brought this test back.</summary>
    public event EventHandler<SavedRow>? CameBack;

    /// <summary>The question for a new name is answered. Null when the test's row isn't on the page any more.</summary>
    public event EventHandler<SavedRow?>? NameAsked;

    /// <summary>What the search finds.</summary>
    public IReadOnlyList<SavedRow> Rows => _rows;

    /// <summary>There is no saved test, whatever the search says.</summary>
    public bool IsEmpty => !Kept.Any();

    /// <summary>Every word has to be in the name, the task or the app's name.</summary>
    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value))
            {
                ShowRows();
            }
        }
    }

    public bool ShowsSearch => _isSearchAsked || Search.Length > 0 || Kept.Count() > Few;

    /// <summary>Says that the search finds nothing; null when it does.</summary>
    public string? NothingFound => Rows.Count == 0 && !IsEmpty ? $"No saved test has “{Words.Short(Search.Trim())}”." : null;

    /// <summary>Why the last thing the tester pressed couldn't be done.</summary>
    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    /// <summary>What Undo brings back; null when there is nothing.</summary>
    public string? DeletedText => _deleted.Text;

    public Command UndoCommand => _deleted.UndoCommand;

    private IEnumerable<SavedRow> Kept => _all.Where(r => !_deleted.Has(r.Test.Id!));

    void ILeavablePage.Left() => _deleted.Finish();

    void ISearchPage.ShowSearch()
    {
        _isSearchAsked = true;
        Raise(nameof(ShowsSearch));
    }

    private void Load()
    {
        var last = _app.Vera.Past.List().Where(t => t.SavedId is not null).DistinctBy(t => t.SavedId).ToDictionary(t => t.SavedId!);
        _all = [.. SavedOpener.List(_app).Select(t => new SavedRow(t, last.GetValueOrDefault(t.Id!), OpenAsync, RenameAsync, Delete))];
        ShowRows();
    }

    private IEnumerable<SavedRow> Found => Kept.Where(r => r.Matches(Search));

    private void ShowRows()
    {
        _rows = [.. Found];
        TellRows();
    }

    private void TellRows()
    {
        Raise(nameof(Rows));
        Raise(nameof(IsEmpty));
        Raise(nameof(ShowsSearch));
        Raise(nameof(NothingFound));
    }

    private async Task OpenAsync(SavedTest test)
    {
        Notice = await SavedOpener.OpenAsync(_app, test);
        if (Notice is not null && !_app.Vera.Saved.Exists(test.Id))
        {
            Load();
        }
    }

    private async Task RenameAsync(SavedTest test)
    {
        Notice = null;
        var question = new QuestionViewModel("Name this test", "Save", "Cancel", name: test.Name);
        if (await _app.AskAsync(question) == Reply.Yes)
        {
            Rename(test, question.Name.Trim());
        }

        NameAsked?.Invoke(this, RowOf(test));
    }

    private SavedRow? RowOf(SavedTest test) => Rows.FirstOrDefault(r => r.Test.Id == test.Id);

    private void Rename(SavedTest test, string name)
    {
        try
        {
            _app.Vera.Saved.Rename(test.Id!, name);
            _app.AfterRename(test);
        }
        catch (FileNotFoundException)
        {
            Notice = SavedOpener.Gone;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice = $"VERA couldn't save the name: {e.Message}";
        }

        // A file that can't be read right now would drop out of the list.
        if (Notice is null || !_app.Vera.Saved.Exists(test.Id))
        {
            Load();
        }
    }

    private void Delete(SavedRow row)
    {
        Notice = null;
        _deleted.Add(row.Test, row.Test.Id!, row.Name);
        _app.AfterDelete(row.Test);
        // The one row, not the list anew: the others stay where they are on the screen.
        _rows.Remove(row);
        TellRows();
    }

    private void Back(SavedTest test)
    {
        Notice = null;
        _app.Keeper.Remember(test.Id!);
        var row = _all.First(r => r.Test.Id == test.Id);
        var at = Found.ToList().IndexOf(row);
        if (at >= 0)
        {
            _rows.Insert(at, row);
        }

        TellRows();
        if (at >= 0)
        {
            CameBack?.Invoke(this, row);
        }
    }

    private void DeleteForGood(SavedTest test)
    {
        // Only what the tester saw: another window may have gone on with it or renamed it, and unread nobody knows.
        var saved = _app.Vera.Saved;
        if (!saved.IsTakenElsewhere(test.Id!) && saved.Find(test.Id) is { } now && now.When == test.When && now.Name == test.Name)
        {
            saved.Delete(test.Id!);
        }
    }
}
