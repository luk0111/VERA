using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Llm;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>One thing VERA can cover, with its tick.</summary>
public sealed class CoverChoice(CoverKinds kind, string name, bool isTicked, bool canChange, Func<CoverChoice, Task> changed) : ObservableObject
{
    private bool _isTicked = isTicked;

    public CoverKinds Kind { get; } = kind;

    public string Name { get; } = name;

    public bool CanChange { get; } = canChange;

    public bool IsTicked
    {
        get => _isTicked;
        set
        {
            if (Set(ref _isTicked, value))
            {
                Unwatched.Start(changed(this));
            }
        }
    }
}

/// <summary>"What should VERA check?": the tester writes it, VERA makes the steps.</summary>
public sealed class WriteTestViewModel : SavablePage, ITestPage
{
    private static readonly CoverKinds[] Kinds =
        [CoverKinds.PrivateText, CoverKinds.Faces, CoverKinds.Documents, CoverKinds.Codes, CoverKinds.Numbers, CoverKinds.Typed, CoverKinds.Photos];

    private readonly AppViewModel _app;
    private readonly Conversation _talk;
    private readonly StepsViewModel? _stepsBefore;
    private ITestSession _session;
    private string _text;
    private string? _error;
    private string? _answer;
    private bool _isWorking;
    private bool _isChoosingCover;
    private bool _isAskingToUncover;
    private string? _covered;
    private CancellationTokenSource? _stop;

    // While VERA's question waits for an answer: what the tester wrote so far, the test first. Empty when nothing was asked.
    private IReadOnlyList<string> _asked;

    // The session that asked: only its model knows the question.
    private ITestSession? _askedBy;

    // The test the session was told last from this page; null when it still knows the one the steps before are for.
    private string? _told;

    // The changed steps the tester said VERA may write new ones over: not asked about again while they stay like that.
    private IReadOnlyList<string> _mayReplace = [];

    /// <param name="talk">Of a new test; null to go on with the conversation there is.</param>
    /// <param name="stepsBefore">The steps the tester came back from, or those of the saved test. They are part of the test until there are new ones.</param>
    /// <param name="asked">What the tester wrote before VERA's question, when that still waits for an answer. The session doesn't know it.</param>
    public WriteTestViewModel(
        AppViewModel app, ITestSession session, string text = "", string? answer = null, Conversation? talk = null, StepsViewModel? stepsBefore = null, IReadOnlyList<string>? asked = null)
        : base(app)
    {
        (_app, _session, _text, _answer, _stepsBefore, _asked) = (app, session, text, answer, stepsBefore, asked ?? []);
        AppName = Words.AppName(session.App.Name);
        _talk = talk ?? app.Talk;
        // Never removed: the conversation is of this test only, and goes when the next one starts.
        _talk.Changed += (_, _) => _app.Post(TalkChanged);
    }

    public RunningAppInfo App => _session.App;

    public string AppName { get; }

    public string Question => $"What should VERA check in {AppName}?";

    public string Text
    {
        get => _text;
        set
        {
            if (!Set(ref _text, value ?? ""))
            {
                return;
            }

            ClearSaved();
            SaveCommand.Refresh();
            RefreshStepsBefore();
            if (!string.IsNullOrWhiteSpace(_text))
            {
                Error = null;
            }
        }
    }

    /// <summary>What the tester and VERA said about this test so far.</summary>
    public IReadOnlyList<TalkLine> Talk => _talk.Lines;

    public bool HasTalk => Talk.Count > 0;

    public string? Error
    {
        get => _error;
        internal set
        {
            if (Set(ref _error, value))
            {
                Raise(nameof(ShowsError));
            }
        }
    }

    /// <summary>Not when the conversation just said it.</summary>
    public bool ShowsError => Error is not null && !IsLastSaid(Error);

    /// <summary>What VERA said instead of writing steps, e.g. that it needs to know more.</summary>
    public string? Answer
    {
        get => _answer;
        private set
        {
            if (Set(ref _answer, value))
            {
                Raise(nameof(ShowsAnswer));
            }
        }
    }

    /// <summary>Not when the conversation just said it.</summary>
    public bool ShowsAnswer => Answer is not null && !IsLastSaid(Answer);

    public bool IsWorking
    {
        get => _isWorking;
        private set
        {
            if (Set(ref _isWorking, value))
            {
                Raise(nameof(CanWrite));
                Raise(nameof(Working));
                SaveCommand.Refresh();
                RefreshStepsBefore();
                _app.RefreshMenu();
            }
        }
    }

    public bool CanWrite => !IsWorking;

    public string Working => _session.Waiting ?? (_session.IsWriting ? "VERA is writing the steps…" : $"VERA is looking at {AppName}…");

    /// <summary>What is covered, in a sentence; null for a model on this computer, which no picture leaves.</summary>
    public string? Covered
    {
        get => _covered;
        private set => Set(ref _covered, value);
    }

    public bool IsChoosingCover
    {
        get => _isChoosingCover;
        private set => Set(ref _isChoosingCover, value);
    }

    public IReadOnlyList<CoverChoice> Covers { get; private set; } = [];

    public Command ChangeCoverCommand => field ??= new Command(() => IsChoosingCover = !IsChoosingCover);

    public Command MakeStepsCommand => field ??= new Command(MakeStepsAsync);

    /// <summary>There are steps to go back to. Steps after which VERA looks again are only for the text their session was told: the rest would be written for that one.</summary>
    public bool HasStepsBefore => _stepsBefore is { CanGoOn: true } steps && (!steps.LooksAgain || (StepsTask == steps.Name && (_told ?? steps.Name) == steps.Name));

    /// <summary>Shows the steps the tester came back from, for the text as it is now.</summary>
    public Command StepsAgainCommand => field ??= new Command(
        () =>
        {
            _stepsBefore!.ComeFrom(this, StepsTask);
            _app.Show(_stepsBefore);
        },
        () => HasStepsBefore && CanWrite);

    /// <summary>While VERA writes the steps, Back only stops that.</summary>
    public Command BackCommand => field ??= new Command(() =>
    {
        if (_stop is not { } stop)
        {
            return _app.NewTestAsync();
        }

        stop.Cancel();
        return Task.CompletedTask;
    });

    private protected override bool CanSave => CanWrite && Snapshot() is not null;

    // The steps before stay in it also when the text changed: the tester may have written them by hand.
    public override SavedTest? Snapshot() => _stepsBefore is not null ? _stepsBefore.SnapshotFor(StepsName, _asked)
        : string.IsNullOrWhiteSpace(Text) && _asked.Count == 0 ? null
        : new SavedTest("", App.Name, default, Text) { Asked = _asked, Talk = Talk };

    /// <summary>Says again what VERA waits for; the window calls it every second.</summary>
    public void Tick() => Raise(nameof(Working));

    public async Task LoadAsync()
    {
        if (await _app.Vera.CoveredAsync(_session.App.Name) is not { } kinds)
        {
            return;
        }

        Covers = [.. Kinds.Where(k => Words.Cover(k) is not null).Select(k => new CoverChoice(
            k, Words.Cover(k)!, kinds.HasFlag(k), canChange: k != CoverKinds.PrivateText || _app.Vera.MayUncover, CoverChangedAsync))];
        Raise(nameof(Covers));
        Covered = Words.Covered(kinds);
    }

    async Task<ObservableObject> ITestPage.WithNewSettingsAsync()
    {
        var session = await _app.Vera.OpenAsync(_session.App);
        _stepsBefore?.GoOnIn(session);
        return await CopyAsync(session);
    }

    /// <summary>This page again, or one with the same text and what VERA asked when the session is another one.</summary>
    internal async Task<WriteTestViewModel> InAsync(ITestSession session, string? answer = null)
    {
        if (session != _session)
        {
            return await CopyAsync(session, answer);
        }

        // The steps can have changed since.
        ClearSaved();
        return this;
    }

    private async Task<WriteTestViewModel> CopyAsync(ITestSession session, string? answer = null)
    {
        var page = new WriteTestViewModel(_app, session, Text, answer, stepsBefore: _stepsBefore, asked: _asked) { _mayReplace = _mayReplace };
        await page.LoadAsync();
        return page;
    }

    // What is in the box. An empty one doesn't take away what the steps are for.
    private string StepsName => string.IsNullOrWhiteSpace(Text) ? _stepsBefore!.Name : Text.Trim();

    // What the steps are for: an answer to VERA's question isn't the test.
    private string StepsTask => _asked is [var first, ..] ? first : StepsName;

    private void RefreshStepsBefore()
    {
        Raise(nameof(HasStepsBefore));
        StepsAgainCommand.Refresh();
    }

    // A question keeps what the tester wrote, so the answer doesn't take the test's place. An empty reply changes nothing: the question still waits.
    private void Remember(StepProposal reply, string what)
    {
        if (reply.Sheet?.Question is not null)
        {
            (_asked, _askedBy) = ([.. _asked, what], _session);
        }
        else if (reply.Text.Length > 0)
        {
            (_asked, _askedBy) = ([], null);
        }
    }

    private bool IsLastSaid(string text) => Talk is [.., { ByVera: true } last] && last.Text == text.Trim();

    private void TalkChanged()
    {
        Raise(nameof(Talk));
        Raise(nameof(HasTalk));
        Raise(nameof(ShowsAnswer));
        Raise(nameof(ShowsError));
    }

    private async Task CoverChangedAsync(CoverChoice choice)
    {
        // Asked, so a slip never uncovers passwords.
        if (choice is { Kind: CoverKinds.PrivateText, IsTicked: false })
        {
            _isAskingToUncover = true;
            var uncover = await _app.AskAsync($"{Words.Company(_app.Vera.Model)} will see passwords, emails and codes shown in {AppName}. Leave them uncovered?", "Leave uncovered", "Keep covered");
            _isAskingToUncover = false;
            if (!uncover)
            {
                choice.IsTicked = true;
                return;
            }
        }

        // Kinds this system can't find stay as they were saved.
        var known = Covers.Aggregate(CoverKinds.None, (all, c) => all | c.Kind);
        var kept = (await _app.Vera.CoveredAsync(_session.App.Name) ?? CoverKinds.Default) & ~known;
        var kinds = Covers.Where(c => c.IsTicked).Aggregate(kept, (all, c) => all | c.Kind);
        if (_isAskingToUncover)
        {
            // Another change is being saved while the question is open: without a yes, passwords stay covered.
            kinds |= CoverKinds.PrivateText;
        }

        await _app.Vera.CoverAsync(_session.App.Name, kinds);
        Covered = Words.Covered(kinds);
    }

    // Only when something would be lost: VERA's own steps can be made again, and saved ones are still there.
    private async Task<bool> MayReplaceStepsAsync()
    {
        if (_stepsBefore is null || Snapshot() is not { ProposedByVera: false } test || test.Steps.All(string.IsNullOrWhiteSpace)
            || test.Steps.SequenceEqual(_mayReplace) || _app.Keeper.HasSteps(test.Steps))
        {
            return true;
        }

        if (!await _app.AskAsync("VERA writes new steps in place of the ones you changed. Go on?", "Write new steps", "Keep my steps"))
        {
            return false;
        }

        _mayReplace = test.Steps;
        return true;
    }

    private async Task MakeStepsAsync()
    {
        if (string.IsNullOrWhiteSpace(Text))
        {
            (Answer, Error) = (null, "Write what to check first");
            return;
        }

        if (!await MayReplaceStepsAsync())
        {
            return;
        }

        (Answer, Error) = (null, null);
        ClearSaved();
        IsChoosingCover = false;
        var what = Text.Trim();
        _session = await _app.StillOpenAsync(_session);
        using var stop = new CancellationTokenSource();
        _stop = stop;
        _app.Talk.Tester(what);
        IsWorking = true;
        try
        {
            // Once the page says that VERA works and has a Stop button, because this can take some seconds.
            await _app.Vera.ClearNoticeAsync(stop.Token);
            _told = _asked is [var first, ..] ? first : what;

            // Away from the window's thread: reading the app and covering a picture take a while.
            var message = _session == _askedBy ? what : string.Join('\n', _asked.Append(what));
            var proposal = await Task.Run(() => _session.WriteStepsAsync(message, stop.Token), stop.Token);
            if (stop.IsCancellationRequested)
            {
                _app.Talk.Tester("Stop.");
                return;
            }

            if (proposal.Problem is { } problem)
            {
                Error = $"VERA couldn't turn that into steps. Say it another way, with what to do and what should happen.\nWhat went wrong: {problem}";
                _app.Talk.Vera(Error);
                _app.CallTester();
            }
            else if (proposal.Steps.Count == 0)
            {
                Remember(proposal, what);
                Answer = proposal.Text.Length > 0 ? proposal.Text : "VERA had no steps for that. Say what to do and what should happen.";
                _app.Talk.Vera(Answer);
                _app.CallTester();
            }
            else
            {
                _app.Talk.Vera($"{proposal.Text}\n{(proposal.Note is { } note ? $"{note}\n" : "")}{Conversation.Numbered(proposal.Steps)}{(proposal.More ? "\nThen I look at the app again and write the next steps." : "")}");
                _app.Show(new StepsViewModel(_app, _session, _told, new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true, proposal.Sheet) { Note = proposal.Note }));
            }
        }
#pragma warning disable CA1031 // The app can be closed and the model can fail in many ways: the tester reads why and tries again.
        catch (Exception e)
#pragma warning restore CA1031
        {
            if (!stop.IsCancellationRequested)
            {
                Error = ModelErrors.Describe(e, _app.Vera.Model);
                _app.Talk.Vera(Error);
                _app.CallTester();
            }
            else
            {
                _app.Talk.Tester("Stop.");
            }
        }
        finally
        {
            _stop = null;
            IsWorking = false;
        }
    }
}
