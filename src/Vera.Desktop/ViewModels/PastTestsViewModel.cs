using System.Runtime.CompilerServices;

using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A test that ran before.</summary>
public sealed class PastRow(
    PastTest test, Action<PastTest> open, Func<PastRow, Task> again, Action<PastRow> star, Func<PastRow, Task> rename, Action<PastRow> delete) : ObservableObject
{
    public PastTest Test { get; private set; } = test;

    /// <summary>On one line.</summary>
    public string Name => Test.Shown.ReplaceLineEndings(" ");

    /// <summary>With a name of its own, the row doesn't say what the task was.</summary>
    public string Tip => Test.Shown == Test.Name ? "See how it went" : Test.Name;

    public Ending Ending { get; } = EndingOf.Test(test);

    public string AppName { get; } = Words.AppName(test.App);

    public string Details => $"{AppName} · {EndingOf.Headline(Ending)} · {Words.When(Test.When)}";

    public bool IsStarred => Test.Starred;

    public string StarTip => IsStarred ? "Remove the star" : "Star";

    public string StarName => IsStarred ? $"Remove the star from “{Name}”" : $"Star “{Name}”";

    public Command OpenCommand => field ??= new Command(() => open(Test));

    public Command AgainCommand => field ??= new Command(() => again(this));

    public Command StarCommand => field ??= new Command(() => star(this));

    public Command RenameCommand => field ??= new Command(() => rename(this));

    public Command DeleteCommand => field ??= new Command(() => delete(this));

    /// <summary>What the search looks in: the name, the task and the app.</summary>
    internal bool Matches(string search) => Words.Matches(search, Name, Test.Name, AppName);

    /// <summary>The test was changed in its file.</summary>
    internal void Show(PastTest changed)
    {
        Test = changed;
        Raise(nameof(Name));
        Raise(nameof(Tip));
        Raise(nameof(IsStarred));
        Raise(nameof(StarTip));
        Raise(nameof(StarName));
    }
}

/// <summary>The tests that ran before, newest first.</summary>
public sealed class PastTestsViewModel : ObservableObject, ILeavablePage, ISearchPage, IDeletingPage
{
    private const string AllApps = "All apps";
    private const string AllResults = "All results";

    /// <summary>As many as are found without a search.</summary>
    private const int Few = 5;

    private readonly AppViewModel _app;
    private readonly Deleted<PastTest> _deleted;
    private readonly ShownRows<PastRow> _shown;

    // Also those that are deleted or that don't fit the search and the filters.
    private IReadOnlyList<PastRow> _all = [];
    private IReadOnlyList<string> _apps = [];
    private string _search = "";
    private string _appName = AllApps;
    private string _result = AllResults;
    private bool _onlyStarred;
    private bool _showsSearch;
    private string? _notice;

    public PastTestsViewModel(AppViewModel app)
    {
        _app = app;
        _shown = new ShownRows<PastRow>(() => Found);
        _deleted = new Deleted<PastTest>(DeleteForGood, Back);
        _deleted.PropertyChanged += (_, _) => Raise(nameof(DeletedText));
        Load();
    }

    /// <summary>Undo is done. Null when no row of the page came back.</summary>
    public event EventHandler<PastRow?>? CameBack;

    /// <summary>A star is given or taken. Null when the test's row isn't on the page any more.</summary>
    public event EventHandler<PastRow?>? StarSet;

    /// <summary>The question for a new name is answered. Null when the test's row isn't on the page any more.</summary>
    public event EventHandler<PastRow?>? NameAsked;

    /// <summary>"Delete all" is answered: true when the tests are deleted.</summary>
    public event EventHandler<bool>? DeleteAllAsked;

    /// <summary>"Run again" left the tester on the page. Null when the test's row isn't on the page any more.</summary>
    public event EventHandler<PastRow?>? Stayed;

    /// <summary>The first of those that fit the search and the filters.</summary>
    public IReadOnlyList<PastRow> Past => _shown.Rows;

    /// <summary>There is no past test, whatever the search and the filters say.</summary>
    public bool IsEmpty => !Kept.Any();

    /// <summary>Every word has to be in the name, the task or the app's name.</summary>
    public string Search
    {
        get => _search;
        set => Filter(ref _search, value);
    }

    /// <summary>All apps first, then those that have a test.</summary>
    public IReadOnlyList<string> Apps => _apps;

    public string App
    {
        get => _appName;
        set => Filter(ref _appName, value);
    }

    public IReadOnlyList<string> Results { get; } = [AllResults, .. Enum.GetValues<Ending>().Select(EndingOf.Headline)];

    public string Result
    {
        get => _result;
        set => Filter(ref _result, value);
    }

    public bool OnlyStarred
    {
        get => _onlyStarred;
        set => Filter(ref _onlyStarred, value);
    }

    /// <summary>The search and the filters are shown; once they are, until the page is left.</summary>
    public bool ShowsSearch => _showsSearch;

    /// <summary>How many of them fit; null when nothing is left out on purpose.</summary>
    public string? CountText => IsFiltered && !IsEmpty ? $"{Found.Count()} of {Kept.Count()} {(Kept.Count() == 1 ? "test" : "tests")}" : null;

    public bool NothingFits => Past.Count == 0 && !IsEmpty;

    /// <summary>Why the last thing the tester pressed couldn't be done.</summary>
    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    public string? DeletedText => _deleted.Text;

    public Command UndoCommand => _deleted.UndoCommand;

    public bool HasMore => _shown.HasMore;

    public Command MoreCommand => field ??= new Command(() =>
    {
        _shown.More();
        TellRows();
    });

    public Command ShowAllCommand => field ??= new Command(() =>
    {
        Unfilter();
        TellFilters();
        _shown.FromTheTop();
        TellRows();
    });

    public Command DeleteAllCommand => field ??= new Command(DeleteAllAsync);

    private IEnumerable<PastRow> Kept => _all.Where(r => !_deleted.Has(r.Test.File!));

    private IEnumerable<PastRow> Found => Kept.Where(Fits);

    private bool IsFiltered => !string.IsNullOrWhiteSpace(Search) || App != AllApps || Result != AllResults || OnlyStarred;

    void ILeavablePage.Left() => _deleted.Finish();

    void ISearchPage.ShowSearch()
    {
        _showsSearch = true;
        Raise(nameof(ShowsSearch));
    }

    private bool Fits(PastRow row) => row.Matches(Search)
        && (App == AllApps || row.AppName == App)
        && (Result == AllResults || EndingOf.Headline(row.Ending) == Result)
        && (!OnlyStarred || row.IsStarred);

    // A box without a choice, e.g. one that is going away, chooses nothing.
    private void Filter<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (value is not null && Set(ref field, value, name))
        {
            _shown.FromTheTop();
            TellRows();
        }
    }

    private void Unfilter() => (_search, _appName, _result, _onlyStarred) = ("", AllApps, AllResults, false);

    private void TellFilters()
    {
        Raise(nameof(Search));
        Raise(nameof(App));
        Raise(nameof(Result));
        Raise(nameof(OnlyStarred));
    }

    private void Load()
    {
        _all = [.. _app.Vera.Past.List().Select(t => new PastRow(t, Open, AgainAsync, Star, RenameAsync, Delete))];

        // The chosen one stays, also without a test. The list is only replaced when it differs: a box loses its choice with its list.
        string[] apps = [AllApps, .. _all.Select(r => r.AppName).Append(App).Where(a => a != AllApps).Distinct().Order(StringComparer.CurrentCultureIgnoreCase)];
        if (!apps.SequenceEqual(_apps))
        {
            _apps = apps;
            Raise(nameof(Apps));
        }

        _shown.Anew();
        TellRows();
    }

    private void TellRows()
    {
        // Never taken back: the box must not go while the tester uses it.
        _showsSearch |= Search.Length > 0 || IsFiltered || Kept.Count() > Few;
        Raise(nameof(Past));
        Raise(nameof(HasMore));
        Raise(nameof(IsEmpty));
        Raise(nameof(ShowsSearch));
        Raise(nameof(CountText));
        Raise(nameof(NothingFits));
    }

    private void Star(PastRow row)
    {
        // What the button says, whatever another window did meanwhile.
        var starred = !row.IsStarred;
        Change(row, t => t with { Starred = starred }, "star");
        StarSet?.Invoke(this, Past.FirstOrDefault(r => r == row));
    }

    private async Task RenameAsync(PastRow row)
    {
        Notice = null;
        var question = new QuestionViewModel("Name this test", "Save", "Cancel", name: row.Name);
        if (await _app.AskAsync(question) == Reply.Yes && question.Name.Trim() is var name && name != row.Name)
        {
            Change(row, t => t with { Title = name, Named = true }, "name");
        }

        NameAsked?.Invoke(this, Past.FirstOrDefault(r => r.Test.File == row.Test.File));
    }

    private void Change(PastRow row, Func<PastTest, PastTest> change, string what)
    {
        Notice = null;
        var past = _app.Vera.Past;
        var file = row.Test.File;
        try
        {
            // Read again: another window can have starred, named or saved it meanwhile.
            if (past.Find(file) is { } now)
            {
                row.Show(past.Update(change(now)));
                if (!Fits(row))
                {
                    _shown.Remove(row);
                }

                TellRows();
            }
            else if (File.Exists(file))
            {
                Notice = $"VERA couldn't save the {what}: The past test can't be read right now. Try again in a moment.";
            }
            else
            {
                Gone();
            }
        }
        catch (FileNotFoundException)
        {
            Gone();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice = $"VERA couldn't save the {what}: {e.Message}";
        }

        void Gone()
        {
            Notice = SavedOpener.Gone;
            Load();
        }
    }

    private void Delete(PastRow row)
    {
        Notice = null;
        _deleted.Add(row.Test, row.Test.File!, row.Name);
        _shown.Remove(row);
        TellRows();
    }

    private void Back(PastTest test)
    {
        Notice = null;
        var row = _all.FirstOrDefault(r => r.Test.File == test.File);

        // Another window can have deleted it: then nothing comes back.
        if (!File.Exists(test.File))
        {
            _all = [.. _all.Where(r => r != row)];
            row = null;
            Notice = SavedOpener.Gone;
        }

        var isShown = row is not null && _shown.Back(row);
        TellRows();
        CameBack?.Invoke(this, isShown ? row : null);
    }

    private void DeleteForGood(PastTest test)
    {
        // Only what the tester saw: another window may have starred, named or saved it, and unread nobody knows.
        var past = _app.Vera.Past;
        if (past.Find(test.File) is { } now && (now.Title, now.Starred, now.SavedId) == (test.Title, test.Starred, test.SavedId))
        {
            past.Delete(now);
        }
    }

    private async Task DeleteAllAsync()
    {
        Notice = null;

        // Also those a filter hides. The ones deleted already aren't counted: for the tester they are gone.
        var all = _app.Vera.Past.List();
        var count = all.Count(t => !_deleted.Has(t.File!));
        var question = count == 1 ? "Delete your past test?" : $"Delete all {count} past tests?";
        if (!await _app.AskAsync($"{question} The result, the conversation and the pictures are gone for good.", "Delete", "Keep"))
        {
            DeleteAllAsked?.Invoke(this, false);
            return;
        }

        try
        {
            foreach (var test in all)
            {
                _app.Vera.Past.Delete(test);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notice = "VERA couldn't delete everything. Close what may have its files open, then try again.";
        }

        _deleted.Finish();
        Unfilter();
        Load();

        // After the list of apps: a box loses its choice with its list.
        TellFilters();
        DeleteAllAsked?.Invoke(this, true);
    }

    private void Open(PastTest test) => _app.Show(new ResultViewModel(_app, test, session: null));

    // The steps are shown first: the app has to be where the test starts, and only the tester knows that.
    private async Task AgainAsync(PastRow row)
    {
        Notice = await RunAgainAsync(_app, row.Test);
        if (_app.Page == this)
        {
            Stayed?.Invoke(this, Past.FirstOrDefault(r => r == row));
        }
    }

    /// <summary>
    /// Opens a past test's steps, ready to run; or says why that can't be done. A test that stopped before its last steps were written starts again from
    /// what the tester asked: the steps it has could pass without testing anything. Asks first when another test is being made.
    /// </summary>
    internal static async Task<string?> RunAgainAsync(AppViewModel app, PastTest test)
    {
        var steps = test.Commands();
        if (steps is null && !test.Unfinished)
        {
            return "VERA can't read the steps of that test any more. Write the test again.";
        }

        var name = Words.AppName(test.App);
        if (app.Vera.Apps().FirstOrDefault(a => a.Name == test.App) is not { } running)
        {
            return $"{name} isn't open. Open {name} first, then choose Run again.";
        }

        await app.LeaveTestAsync(async () =>
        {
            var session = await app.Vera.OpenAsync(running);
            var talk = new Conversation(test.Talk);
            if (steps is null || test.Unfinished)
            {
                var kept = TestKeeper.KeptOf(test, app.Vera.Saved) is { Steps.Count: > 0 } saved ? new StepsViewModel(app, session, saved) : null;
                var write = new WriteTestViewModel(app, session, test.Name, "This test stopped before all its steps were written, so VERA has to write them again.", talk, kept);
                await write.LoadAsync();
                app.GoOn(test, talk, write);
                return;
            }

            app.GoOn(test, talk, new StepsViewModel(app, session, test.Name, new TestPlan(steps, LookAgain: false, test.ProposedByVera, test.Sheet)));
        });
        return null;
    }
}
