using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A test the tester kept, or the draft of one.</summary>
/// <param name="last">Its newest run; null when it never ran.</param>
/// <param name="pick">Called when it is picked, or not picked any more.</param>
public sealed class SavedRow(SavedTest test, PastTest? last, Func<SavedTest, Task> open, Func<SavedTest, Task> rename, Action<SavedRow> delete, Action<SavedRow> pick) : ObservableObject
{
    private bool _isPicked;

    public SavedTest Test { get; } = test;

    /// <summary>On one line. A draft has no name of its own.</summary>
    public string Name { get; } = NameOf(test);

    public string Details { get; } = DetailsOf(test, last);

    public bool IsDraft => Test.IsDraft;

    /// <summary>Only what is finished can be picked, to run it with others.</summary>
    public bool CanPick => !IsDraft;

    public bool IsPicked
    {
        get => _isPicked;
        set
        {
            if (Set(ref _isPicked, value))
            {
                pick(this);
            }
        }
    }

    public Command OpenCommand => field ??= new Command(() => open(Test));

    public Command RenameCommand => field ??= new Command(() => rename(Test), () => !IsDraft);

    public Command DeleteCommand => field ??= new Command(() => delete(this));

    /// <summary>What the search looks in: the name, the task and the app.</summary>
    internal bool Matches(string search) => Words.Matches(search, [Name, Test.What, .. Test.Asked, Words.AppName(Test.App)]);

    internal static string NameOf(SavedTest test) => (string.IsNullOrWhiteSpace(test.Name) ? AppViewModel.NameFor(test) : test.Name).ReplaceLineEndings(" ");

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
public sealed class SavedTestsViewModel : ObservableObject, ILeavablePage, ISearchPage, IDeletingPage
{
    /// <summary>As many as are found without a search.</summary>
    private const int Few = 5;

    private readonly AppViewModel _app;
    private readonly Deleted<SavedTest> _deleted;
    private readonly ShownRows<SavedRow> _shown;

    // By Id: the rows are made anew after a rename.
    private readonly HashSet<string> _picked = [];

    // Also those that are deleted or that the search doesn't find.
    private IReadOnlyList<SavedRow> _all = [];
    private string _search = "";
    private bool _showsSearch;
    private string? _notice;

    public SavedTestsViewModel(AppViewModel app)
    {
        _app = app;
        _shown = new ShownRows<SavedRow>(() => Found);
        _deleted = new Deleted<SavedTest>(DeleteForGood, Back);
        _deleted.PropertyChanged += (_, _) => Raise(nameof(DeletedText));
        Load();
    }

    /// <summary>Undo is done. Null when no row of the page came back.</summary>
    public event EventHandler<SavedRow?>? CameBack;

    /// <summary>The question for a new name is answered. Null when the test's row isn't on the page any more.</summary>
    public event EventHandler<SavedRow?>? NameAsked;

    /// <summary>The picked tests didn't run, because the tester stays here.</summary>
    public event EventHandler? Stayed;

    /// <summary>The first of what the search finds.</summary>
    public IReadOnlyList<SavedRow> Rows => _shown.Rows;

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
                _shown.FromTheTop();
                TellRows();
            }
        }
    }

    /// <summary>The search is shown; once it is, until the page is left.</summary>
    public bool ShowsSearch => _showsSearch;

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

    /// <summary>The search finds more than are shown.</summary>
    public bool HasMore => _shown.HasMore;

    public Command MoreCommand => field ??= new Command(() =>
    {
        _shown.More();
        TellRows();
    });

    /// <summary>What the button says that runs the picked tests, also those the search hides; null when none is picked.</summary>
    public string? RunText => Picked.Count() switch
    {
        0 => null,
        1 => "Run 1 test",
        var count => $"Run {count} tests",
    };

    /// <summary>Runs the picked tests in the order of the list.</summary>
    public Command RunCommand => field ??= new Command(async () =>
    {
        await _app.RunRowAsync([.. Picked.Select(r => r.Test)]);
        if (_app.Page == this)
        {
            Stayed?.Invoke(this, EventArgs.Empty);
        }
    });

    private IEnumerable<SavedRow> Picked => Kept.Where(r => r.IsPicked);

    private IEnumerable<SavedRow> Kept => _all.Where(r => !_deleted.Has(r.Test.Id!));

    void ILeavablePage.Left() => _deleted.Finish();

    void ISearchPage.ShowSearch()
    {
        _showsSearch = true;
        Raise(nameof(ShowsSearch));
    }

    private void Load()
    {
        var last = _app.Vera.Past.List().Where(t => t.SavedId is not null).DistinctBy(t => t.SavedId).ToDictionary(t => t.SavedId!);
        _all = [.. SavedOpener.List(_app).Select(t => new SavedRow(t, last.GetValueOrDefault(t.Id!), OpenAsync, RenameAsync, Delete, Pick) { IsPicked = _picked.Contains(t.Id!) })];
        _shown.Anew();
        TellRows();
    }

    private IEnumerable<SavedRow> Found => Kept.Where(r => r.Matches(Search));

    private void TellRows()
    {
        // Never taken back: the box must not go while the tester uses it.
        _showsSearch |= Search.Length > 0 || Kept.Count() > Few;
        Raise(nameof(Rows));
        Raise(nameof(HasMore));
        Raise(nameof(IsEmpty));
        Raise(nameof(ShowsSearch));
        Raise(nameof(NothingFound));
        Raise(nameof(RunText));
    }

    private void Pick(SavedRow row)
    {
        _ = row.IsPicked ? _picked.Add(row.Test.Id!) : _picked.Remove(row.Test.Id!);
        Raise(nameof(RunText));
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
        _shown.Remove(row);
        TellRows();
    }

    private void Back(SavedTest test)
    {
        Notice = null;
        // Its file may have gone, and the list been read again.
        var row = _all.FirstOrDefault(r => r.Test.Id == test.Id);
        if (!_app.Vera.Saved.Exists(test.Id))
        {
            // Another window deleted it: then nothing comes back.
            _all = [.. _all.Where(r => r != row)];
            row = null;
            Notice = SavedOpener.Gone;
        }
        else if (row is not null)
        {
            _app.Keeper.Remember(test.Id!);
        }

        var isShown = row is not null && _shown.Back(row);
        TellRows();
        CameBack?.Invoke(this, isShown ? row : null);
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
