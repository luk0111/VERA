using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>What the menu on the left leads to.</summary>
public enum Section
{
    Home,
    Test,
    Saved,
    Past,
    Settings,
}

/// <summary>What a press of keys asks for.</summary>
internal enum Shortcut
{
    /// <summary>Makes the steps, or runs the test.</summary>
    Go,
    Save,
    NewTest,
    Search,
}

/// <summary>A page of a test that isn't running, which the tester can leave and come back to.</summary>
internal interface ITestPage
{
    /// <summary>The model or the way of looking changed in Settings meanwhile.</summary>
    /// <returns>The page to go on with.</returns>
    Task<ObservableObject> WithNewSettingsAsync();
}

/// <summary>A page with a search box, named <c>SearchBox</c> in its view.</summary>
internal interface ISearchPage
{
    /// <summary>Shows the box, also when there are too few to need it.</summary>
    void ShowSearch();
}

/// <summary>The window: which screen is open, and the question over it.</summary>
/// <param name="post">Runs something on the window's thread: the test runs on another one.</param>
#pragma warning disable CA1001 // The line of questions holds nothing to let go of: its wait handle is never asked for.
public sealed class AppViewModel(IVera vera, ThemeViewModel theme, Action<Action> post) : ObservableObject
#pragma warning restore CA1001
{
    private readonly CancellationTokenSource _closing = new(); // It holds nothing to let go of: no timer, no wait handle.
    private ObservableObject? _page;
    private ObservableObject? _test;
    private (string?, bool) _testSettings;
    private readonly SemaphoreSlim _line = new(1, 1); // One question at a time: a second one would hide the first for good.
    private QuestionViewModel? _question;
    private RunningAppInfo? _offer;
    private bool _isOpening;

    // The tester said that the test may go, and the next page isn't there yet: nobody else asks about it then.
    private bool _mayGo;

    // The row of tests that is on, also between two of them; null when there is none.
    private Running? _row;

    // The test the tester said what to do with, since VERA began to close.
    private TestKeeper? _answered;

    public IVera Vera { get; } = vera;

    public ThemeViewModel Theme { get; } = theme;

    /// <summary>VERA's icon shows on the screen. Changed in Settings and from the icon's own menu.</summary>
    public bool FloatingIcon
    {
        get => Vera.Settings.FloatingIcon;
        set
        {
            if (value != FloatingIcon)
            {
                Unwatched.Start(Vera.ChangeAsync(s => s with { FloatingIcon = value }));
                Raise();
            }
        }
    }

    /// <summary>Of the test that is being made, runs or just ran.</summary>
    internal Conversation Talk { get; private set; } = new();

    /// <summary>Asks where a report goes. Gets the name to start with, gives the path; null when the tester changed their mind. Set by the window.</summary>
    internal Func<string, Task<string?>>? PickReportFile { get; set; }

    /// <summary>Opens a file with the computer's own program for it. Set by the window.</summary>
    internal Func<string, Task>? OpenFile { get; set; }

    /// <summary>Over once VERA closes: what is only being written for the tester stops then.</summary>
    internal CancellationToken Closing => _closing.Token;

    internal void StopReports() => _closing.Cancel();

    /// <summary>What of the test that is being made is saved.</summary>
    internal TestKeeper Keeper { get; private set; } = new(vera.Saved);

    public ObservableObject? Page
    {
        get => _page;
        private set
        {
            var before = _page;
            if (Set(ref _page, value))
            {
                (before as ILeavablePage)?.Left();
                Offer = null;
                if (value is PickAppViewModel or WriteTestViewModel or StepsViewModel or ResultViewModel { IsPast: false } or SeriesViewModel)
                {
                    (_test, _testSettings) = (value, ModelSettings);
                }

                Raise(nameof(HasMenu));
                Raise(nameof(HasTopBar));
                Raise(nameof(IsTest));
                Raise(nameof(IsSaved));
                Raise(nameof(IsPast));
                Raise(nameof(IsSettings));
                RefreshMenu();
                KeepDraft();
                (value as ResultViewModel)?.Compare();
            }
        }
    }

    public QuestionViewModel? Question
    {
        get => _question;
        private set
        {
            if (Set(ref _question, value))
            {
                Raise(nameof(HasQuestion));
                Raise(nameof(CanUsePage));
            }
        }
    }

    public bool HasQuestion => Question is not null;

    /// <summary>The test being made is being left, or an app is being opened, and the next page isn't shown yet. For a row of tests until all of it is over.</summary>
    public bool IsOpening
    {
        get => _isOpening;
        private set
        {
            if (Set(ref _isOpening, value))
            {
                Raise(nameof(CanUsePage));
                RefreshMenu();
            }
        }
    }

    // While an app opens, what is covered is already chosen for it: the page of the one before must not act any more.
    public bool CanUsePage => !HasQuestion && !IsOpening;

    /// <summary>Another app that was in front when the icon was pressed, while a test of the one before is being written.</summary>
    public RunningAppInfo? Offer
    {
        get => _offer;
        private set
        {
            if (Set(ref _offer, value))
            {
                Raise(nameof(OfferText));
            }
        }
    }

    public string? OfferText => Offer is null ? null : $"Test {Words.AppName(Offer.Name)} instead";

    /// <summary>Not on the front page or before VERA is set up, and not while a test runs: VERA's window is small then, and the model must not change under it.</summary>
    public bool HasMenu => Page is not (null or HomeViewModel or SetupViewModel or RunViewModel);

    /// <summary>VERA's name on top of the pages without the menu. The front page has it in big.</summary>
    public bool HasTopBar => !HasMenu && Page is not HomeViewModel;

    public bool IsTest => Section == Section.Test;

    public bool IsSaved => Section == Section.Saved;

    public bool IsPast => Section == Section.Past;

    public bool IsSettings => Section == Section.Settings;

    /// <summary>The test where the tester left it. From its result, or from the list of apps, a new one.</summary>
    public Command TestCommand => field ??= new Command(OpenTestAsync, () => CanUseMenu);

    /// <summary>VERA's name in the menu leads back to the front page.</summary>
    public Command HomeCommand => field ??= new Command(() => Leave(() => new HomeViewModel(this)), () => CanUseMenu);

    public Command SavedCommand => field ??= new Command(
        () =>
        {
            // Else a second click would delete for good what Undo can still bring back.
            if (!IsSaved)
            {
                Leave(() => new SavedTestsViewModel(this));
            }
        },
        () => CanUseMenu);

    public Command PastCommand => field ??= new Command(
        () =>
        {
            // As for the saved tests: Undo can still bring back what was deleted here.
            if (Page is not PastTestsViewModel)
            {
                Leave(() => new PastTestsViewModel(this));
            }
        },
        () => CanUseMenu);

    public Command SettingsCommand => field ??= new Command(
        () =>
        {
            if (!IsSettings)
            {
                Page = new SettingsViewModel(this);
            }
        },
        () => CanUseMenu);

    /// <summary>Leaves the test that is being written, after asking, for one of <see cref="Offer"/>.</summary>
    public Command TakeOfferCommand => field ??= new Command(() => OpeningAsync(() => OpenAppAsync(Offer, DropOffer)), () => !IsOpening && !IsWritingSteps);

    private Section Section => Page switch
    {
        HomeViewModel or SetupViewModel => Section.Home,
        SettingsViewModel => Section.Settings,
        SavedTestsViewModel => Section.Saved,
        PastTestsViewModel or ResultViewModel { IsInPastTests: true } => Section.Past,
        _ => Section.Test,
    };

    // While VERA writes the steps the page waits for them.
    private bool IsWritingSteps => Page is WriteTestViewModel { IsWorking: true };

    private bool CanUseMenu => !IsOpening && (Page is HomeViewModel || (HasMenu && !IsWritingSteps));

    // Settings with a model that doesn't answer can't be left for a test: the setup comes first.
    private SetupViewModel? NeededSetup => Page is SettingsViewModel { Setup: { IsReady: false, Model.IsChecking: false } setup } ? setup : null;

    // The test being made, when leaving it would lose something. One that ran is in the past tests.
    private SavedTest? Unsaved =>
        _test is ISavablePage page and not ResultViewModel && page.Snapshot() is { } snapshot && Keeper.IsUnsaved(snapshot) ? snapshot : null;

    // The test that runs, or the row of them.
    private Running? Running => _row ?? (Page as RunViewModel)?.Running;

    // What a test was opened with.
    private (string?, bool) ModelSettings => (Vera.Settings.SelectedProfile, Vera.Settings.PictureOnly);

    /// <summary>Opens the setup when something is missing, else the front page.</summary>
    public async Task StartAsync()
    {
        var setup = new SetupViewModel(this);
        Page = setup;
        await setup.CheckAsync();
        // The tester may have gone on already while a slow first check still ran.
        if (setup.IsReady && Page == setup)
        {
            Page = new HomeViewModel(this);
        }
    }

    /// <summary>Does what the button for a shortcut does.</summary>
    /// <returns>False when it means nothing now.</returns>
    internal bool Do(Shortcut shortcut)
    {
        if (!CanUsePage || IsWritingSteps || Page is RunViewModel)
        {
            return false;
        }

        switch (shortcut)
        {
            case Shortcut.Go:
                return Press(Page switch
                {
                    WriteTestViewModel write => write.MakeStepsCommand,
                    StepsViewModel steps => steps.RunCommand,
                    _ => null,
                });
            case Shortcut.Save:
                return Press((Page as ISavablePage)?.SaveCommand);
            case Shortcut.NewTest when CanUseMenu:
                // As from the menu: a model that doesn't answer can't test anything.
                if (NeededSetup is { } setup)
                {
                    Page = setup;
                }
                else
                {
                    Unwatched.Start(NewTestAsync());
                }

                return true;
            case Shortcut.Search when Page is ISearchPage search:
                search.ShowSearch();
                return true;
            default:
                return false;
        }

        static bool Press(Command? button)
        {
            if (button?.CanExecute() != true)
            {
                return false;
            }

            button.Execute();
            return true;
        }
    }

    /// <summary>Goes on with a test that is being written, else starts with the apps.</summary>
    internal Task StartTestingAsync()
    {
        if (_test is WriteTestViewModel or StepsViewModel)
        {
            return OpenTestAsync();
        }

        PickApp();
        return Task.CompletedTask;
    }

    /// <summary>What a press on the icon opens: the test that is being written, else one of the app that was in front.</summary>
    /// <param name="front">That app; null when it can't be told.</param>
    public async Task OpenFromIconAsync(RunningAppInfo? front)
    {
        if (IsOpening || HasQuestion || Page is SetupViewModel or RunViewModel || IsWritingSteps)
        {
            return;
        }

        if (NeededSetup is { } setup)
        {
            Page = setup;
            return;
        }

        await OpeningAsync(() => OpenForAsync(front));
    }

    private async Task OpeningAsync(Func<Task> open)
    {
        IsOpening = true;
        try
        {
            await open();
        }
        finally
        {
            (_mayGo, IsOpening) = (false, false);
        }
    }

    private async Task OpenForAsync(RunningAppInfo? front)
    {
        var (isKept, app) = _test switch
        {
            StepsViewModel steps => (true, steps.App),
            WriteTestViewModel write => (write.Snapshot() is not null || IsSame(write.App, front), write.App),
            _ => (false, null),
        };

        if (!isKept)
        {
            await OpenAppAsync(front, PickApp);
            return;
        }

        await OpenTestAsync();
        if (Page is WriteTestViewModel or StepsViewModel)
        {
            // Its app closed and opened again is not another one: the text goes on with it.
            var isReopened = front?.Name == app!.Name && IsGone(app, Vera.Apps());
            Offer = IsSame(app, front) || isReopened ? null : front;
        }
    }

    public void PickApp(string? notice = null)
    {
        LeaveResult();
        Page = new PickAppViewModel(this, notice);
    }

    // For right before another test takes its place. A run that couldn't be kept is only in its draft, which the front page offers from now on.
    private void LeaveResult()
    {
        if (_test is ResultViewModel { IsKept: false })
        {
            Keeper.LeaveDraft();
        }
    }

    /// <summary>Asks what to do with the test being made. True when it may go: saved, not wanted, or nothing to lose.</summary>
    /// <remarks>Its draft stays until another test begins, because the other app can still fail to open.</remarks>
    /// <param name="closes">VERA closes; else only this test is left.</param>
    internal Task<bool> MayLeaveTestAsync(bool closes = false) => InLineAsync(async () =>
    {
        var mayGo = _mayGo || await AskToSaveAsync(closes ? "before VERA closes?" : "before you leave it?");
        _mayGo = mayGo && IsOpening;
        return mayGo;
    });

    // In line: the question before this one can have saved the test, or another test has taken its place.
    private async Task<bool> AskToSaveAsync(string before)
    {
        // Both of the test that is asked about, whatever opens meanwhile.
        var (keeper, snapshot) = (Keeper, Unsaved);
        if (snapshot is null)
        {
            return true;
        }

        keeper.Refresh();

        // On another page the tester doesn't see which test it is about. While the test runs, it is the one on the screen.
        var question = Page == _test || Page is RunViewModel
            ? $"Save this test {before}"
            : $"“{Words.Short(SavedRow.NameOf(snapshot with { Name = keeper.SavedName ?? "" }))}” isn't saved. Save it {before}";
        var asked = new QuestionViewModel(question, "Save", "Don't save", stay: "Stay here", name: keeper.StartName ?? NameFor(snapshot));
        var reply = await ShowAsync(asked);
        _answered = reply == Reply.Stay ? null : keeper;
        if (reply != Reply.Yes)
        {
            return reply == Reply.No;
        }

        // It has a name, so this asks nothing.
        var (_, problem) = await SaveTestAsync(snapshot, keeper, name: asked.Name.Trim());
        if (problem is not null)
        {
            // Another page can be open.
            await OpenTestAsync();
        }

        // After a change in Settings the test is on a new page.
        (_test as SavablePage)?.SaveProblem = problem;
        return problem is null;
    }

    /// <summary>How long VERA waits for a stopped test before it closes: a model that doesn't answer must not keep it open.</summary>
    internal TimeSpan TimeToStop { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>False when closing now would lose something or cut a test off.</summary>
    internal bool CanCloseNow => Running is null && Unsaved is null;

    /// <summary>Asks what there is to ask before VERA closes. True when it may.</summary>
    internal async Task<bool> MayCloseAsync()
    {
        Running? waited = null;
        _answered = null;
        do
        {
            // First: one that ran is in the past tests, so there is nothing more to ask about it.
            if (Running is { } run)
            {
                if (!await run.AskToStopAsync("A test is running. Stop it and close VERA?", "Stop and close"))
                {
                    return false;
                }

                await Task.WhenAny(run.Ended, Task.Delay(TimeToStop));
                waited = run;
                if (run.CouldntBeKept && run.Ended.IsCompleted)
                {
                    // Its page says so, and the tester has to be able to read it.
                    return false;
                }
            }

            if (!await MayLeaveTestAsync(closes: true))
            {
                return false;
            }
        }
        while (Running is { } other && other != waited); // It started while VERA asked.

        if (Page is WriteTestViewModel { IsWorking: true } write)
        {
            write.BackCommand.Execute();
        }

        return true;
    }

    /// <summary>Stops the test that runs, or the whole row, without asking: for when VERA closes whatever happens.</summary>
    internal void StopRunning() => Running?.Stop();

    /// <summary>For right before VERA closes, when it asked: no draft is left of a test that the tester didn't want.</summary>
    /// <remarks>Of one that ran and couldn't be kept only when it was asked about before it ended.</remarks>
    internal void DropUnsaved()
    {
        if (Unsaved is not null || _answered == Keeper)
        {
            Keeper.Drop();
        }
    }

    /// <summary>Writes the draft of the test being made when something changed, also while the test runs. The window calls it every second, and before it closes without asking.</summary>
    internal void KeepDraft()
    {
        switch (_test)
        {
            // Again on the list of apps: the file of a draft nobody wants can have been held for a moment.
            case PickAppViewModel or SeriesViewModel or ResultViewModel { IsKept: true }:
                Keeper.KeepDraft(null);
                break;
            case ResultViewModel result:
                // The run is nowhere else, so its draft stays as it was: the page before knew more. Without one the result is all there is.
                if (!Keeper.HasDraft)
                {
                    // A shortened one must not be tied to the saved test: Save there would go over it.
                    Keeper.LeaveNewer(result.Run);
                    Keeper.KeepDraft(result.Snapshot());
                }

                break;
            case ISavablePage page:
                Keeper.KeepDraft(page.Snapshot());
                break;
        }
    }

    /// <summary>Leaves the test being made, after asking, for the page that <paramref name="open"/> shows. Does nothing while it is being left already.</summary>
    internal Task LeaveTestAsync(Func<Task> open) => IsOpening ? Task.CompletedTask : OpeningAsync(async () =>
    {
        if (await MayLeaveTestAsync())
        {
            await open();
        }
    });

    /// <summary>Leaves the test being made, after asking, for the list of apps.</summary>
    internal Task NewTestAsync() => LeaveTestAsync(() =>
    {
        PickApp();
        Keeper.Drop();
        return Task.CompletedTask;
    });

    public async Task WriteTestAsync(RunningAppInfo app)
    {
        var talk = new Conversation();
        var write = new WriteTestViewModel(this, await Vera.OpenAsync(app), talk: talk);
        await write.LoadAsync();
        // Only now: an app that fails to open leaves the test before it as it was.
        Talk = talk;
        LeaveResult();
        Keeper = Keeper.Next();
        Keeper.Begin();
        Page = write;
    }

    // A title changes as the tester works, so it doesn't tell apps apart.
    private static bool IsSame(RunningAppInfo app, RunningAppInfo? other) => other is not null && app.ProcessId == other.ProcessId && app.Window == other.Window;

    private static bool IsGone(RunningAppInfo app, IReadOnlyList<RunningAppInfo> running) => running.All(a => a.ProcessId != app.ProcessId);

    // What is being written stays: only another test takes its place.
    private void DropOffer(string why)
    {
        Offer = null;
        switch (Page)
        {
            case WriteTestViewModel write:
                write.Error = why;
                break;
            case StepsViewModel steps:
                steps.Error = why;
                break;
        }
    }

    // The app may have been closed since the icon was pressed, and maybe opened again. When it is gone, that is told to the caller.
    private async Task OpenAppAsync(RunningAppInfo? app, Action<string> gone)
    {
        if (app is null)
        {
            PickApp();
            return;
        }

        var apps = Vera.Apps();
        // While its process runs, another one of the same name is not it, also when this window is gone.
        if ((apps.FirstOrDefault(a => IsSame(app, a)) ?? (IsGone(app, apps) ? apps.FirstOrDefault(a => a.Name == app.Name) : app)) is { } open)
        {
            if (await MayLeaveTestAsync())
            {
                await WriteTestAsync(open);
            }
        }
        else
        {
            gone($"{Words.AppName(app.Name)} isn't open any more.");
        }
    }

    /// <summary>The test as it is, or a new one when its app was closed and opened again since: that is another process.</summary>
    internal async Task<ITestSession> StillOpenAsync(ITestSession session)
    {
        var apps = Vera.Apps();
        return IsGone(session.App, apps) && apps.FirstOrDefault(a => a.Name == session.App.Name) is { } again
            ? await Vera.OpenAsync(again)
            : session;
    }

    public void RunTest(ITestSession session, string name, TestPlan plan)
    {
        var run = new RunViewModel(this, session, name, plan);
        Page = run;
        Unwatched.Start(run.RunAsync());
    }

    /// <summary>Leaves the test being made, after asking, and runs these one after another. Then shows how they went.</summary>
    internal Task RunRowAsync(IReadOnlyList<SavedTest> tests) => LeaveTestAsync(async () =>
    {
        var series = new SeriesViewModel(this, tests);

        // Before the first one: nobody asks again about the test that is left.
        LeaveResult();
        (_test, _testSettings, _row) = (series, ModelSettings, series.Running);
        try
        {
            await series.RunAsync();
            Page = series;

            // As after a single test.
            if (!series.Running.IsStopping)
            {
                TellDone(series.Headline, series.Apps);
            }
        }
        finally
        {
            // Whatever went wrong: else VERA would think the row still runs, and the floating window would have no page.
            (_row, Page) = (null, series);
            await series.Running.EndAsync();
        }
    });

    internal void Show(ObservableObject page) => Page = page;

    /// <summary>Goes on with a test that ran on this page, and with what was said then. When it is in the past tests, nothing is unsaved until something changes.</summary>
    internal void GoOn(PastTest test, Conversation talk, SavablePage page)
    {
        // One that isn't in the past tests is the one of the result that is left.
        var isKept = test.File is not null || _test is ResultViewModel { IsKept: true };
        if (test.File is not null)
        {
            LeaveResult();
        }

        Talk = talk;
        Keeper = Keeper.Next();
        Keeper.Begin(test);
        if (isKept)
        {
            Keeper.Clean(page.Snapshot());
        }

        Page = page;
    }

    /// <summary>Goes on with a saved test or a draft on this page, and with what was said then. A draft is still unsaved.</summary>
    internal void GoOn(SavedTest test, Conversation talk, SavablePage page)
    {
        LeaveResult();
        Talk = talk;
        Keeper = Keeper.Next();
        Keeper.Begin(test);
        if (!test.IsDraft)
        {
            Keeper.Clean(page.Snapshot());
        }

        Page = page;
    }

    /// <summary>Saves over the saved test it is, else asks for a name first.</summary>
    /// <param name="keeper">Of a test that isn't the one being made; null for that one.</param>
    /// <param name="run">What the snapshot is of: a saved test that is ahead of it is never written over. Null when it isn't of a run.</param>
    /// <param name="name">What the tester called it already; null to take the saved test's name or ask.</param>
    /// <param name="ownName">What a question for a name starts with, when the tester named the run.</param>
    /// <returns>The saved test, or why not; both null when the tester chose not to.</returns>
    internal async Task<(SavedTest? Saved, string? Problem)> SaveTestAsync(SavedTest snapshot, TestKeeper? keeper = null, PastTest? run = null, string? name = null, string? ownName = null)
    {
        keeper ??= Keeper;
        try
        {
            var newer = keeper.AheadOf(run);
            if (newer is not null && TestKeeper.IsSame(newer, snapshot))
            {
                // It is in the file already, with what was said since: nothing to write, and no draft to keep.
                keeper.Clean(snapshot);
                keeper.KeepDraft(snapshot);
                return (newer, null);
            }

            name ??= newer is null ? keeper.SavedName : null;
            if (name is not null)
            {
                return (keeper.Save(snapshot, name, asNew: newer is not null), null);
            }

            // Saved before the next question comes, which can be about this test.
            return await InLineAsync<(SavedTest?, string?)>(async () =>
            {
                var question = new QuestionViewModel("Name this test", "Save", "Cancel", name: ownName ?? keeper.StartName ?? NameFor(snapshot));
                return await ShowAsync(question) == Reply.Yes ? (keeper.Save(snapshot, question.Name.Trim(), asNew: newer is not null), null) : default;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (null, $"VERA couldn't save the test: {e.Message}");
        }
    }

    /// <summary>A saved test has another name now: the test being made can be of it.</summary>
    internal void AfterRename(SavedTest test)
    {
        if (test.Id == Keeper.SavedId)
        {
            Keeper.Refresh();
            (_test as SavablePage)?.ClearSaved();
        }
    }

    /// <summary>A saved test is deleted: when the test being made is of it, nothing of that one is saved any more.</summary>
    internal void AfterDelete(SavedTest test)
    {
        if (test.Id == Keeper.SavedId)
        {
            Keeper.Forget();
            (_test as SavablePage)?.ClearSaved();
        }
    }

    /// <summary>What a test is called until the tester names it: the first line of what was asked, at most 80 characters.</summary>
    internal static string NameFor(SavedTest snapshot) => Words.Short(TaskOf(snapshot).Trim().ReplaceLineEndings("\n").Split('\n')[0].TrimEnd());

    /// <summary>What was asked for first; the text after VERA's question only answers it.</summary>
    internal static string TaskOf(SavedTest test) => test.Asked is [var first, ..] ? first : test.What;

    internal void RefreshMenu()
    {
        HomeCommand.Refresh();
        TestCommand.Refresh();
        SavedCommand.Refresh();
        PastCommand.Refresh();
        SettingsCommand.Refresh();
        TakeOfferCommand.Refresh();
    }

    private async Task OpenTestAsync()
    {
        // A result of a row that isn't in the past tests is under Test too, and Test is the way back to the row.
        if (IsTest && Page is not ResultViewModel { IsPast: true })
        {
            // What is being written is never thrown away by a click on the menu; Back does that.
            if (Page is not (WriteTestViewModel or StepsViewModel))
            {
                PickApp();
            }

            return;
        }

        if (_test is null or PickAppViewModel)
        {
            Leave(() => new PickAppViewModel(this));
            return;
        }

        var page = _test;
        if (_testSettings != ModelSettings && page is ITestPage test)
        {
            page = await test.WithNewSettingsAsync();
        }

        Leave(() => page);
    }

    private void Leave(Func<ObservableObject> open)
    {
        // First: the next page must not list what goes now.
        LeavePage();

        // A model that doesn't answer can't test anything.
        Page = (ObservableObject?)NeededSetup ?? open();
    }

    /// <summary>Finishes what the open page still has to do. For right before another page is made, and when VERA closes for good.</summary>
    internal void LeavePage() => (Page as ILeavablePage)?.Left();

    internal void Post(Action action) => post(action);

    /// <summary>The computer says that a test, or a row of them, is over. Only once the result is shown: before that it could get into VERA's pictures.</summary>
    internal void TellDone(string headline, string what)
    {
        if (Vera.Settings.Notify)
        {
            Vera.Notify(headline, Words.Notice(what));
        }
    }

    /// <summary>A sound, because VERA can't go on without the tester. Never a notification, which could cover the app or get into VERA's pictures.</summary>
    internal void CallTester()
    {
        if (Vera.Settings.Notify)
        {
            Vera.Chime();
        }
    }

    /// <summary>Asks over whatever screen is open, after the questions asked before. Can be called from any thread.</summary>
    /// <param name="ct">Takes the question away; the answer is then no.</param>
    public async Task<bool> AskAsync(string text, string yes = "Yes", string no = "No", CancellationToken ct = default) =>
        await AskAsync(new QuestionViewModel(text, yes, no), ct) == Reply.Yes;

    /// <summary>Says that something nobody expected went wrong. Can be called from any thread.</summary>
    internal Task TellAsync(Exception error) =>
        AskAsync(new QuestionViewModel($"Something went wrong: {ModelErrors.Describe(error, Vera.Model)}", yes: null, "OK"));

    /// <param name="ct">Takes the question away, or keeps it from being shown; the answer is then the safe one.</param>
    internal async Task<Reply> AskAsync(QuestionViewModel question, CancellationToken ct = default)
    {
        await using var taken = ct.Register(question.CloseSafely);
        try
        {
            return await InLineAsync(() => ShowAsync(question), ct);
        }
        catch (OperationCanceledException)
        {
            return await question.Answer;
        }
    }

    // After the questions asked before. The next one comes when all of this is done, so nothing in it may ask in line again.
    private async Task<T> InLineAsync<T>(Func<Task<T>> ask, CancellationToken ct = default)
    {
        await _line.WaitAsync(ct);
        try
        {
            return await ask();
        }
        finally
        {
            _line.Release();
        }
    }

    // Only in line: it would take the place of the question that is open.
    private async Task<Reply> ShowAsync(QuestionViewModel question)
    {
        if (question.Known?.Invoke() is { } known)
        {
            question.Close(known);
        }

        if (!question.Answer.IsCompleted)
        {
            post(() => Question = question);
            await question.Answer;
            // Before the next one opens, so that one starts with its safe answer picked.
            post(() => Question = null);
        }

        return await question.Answer;
    }
}
