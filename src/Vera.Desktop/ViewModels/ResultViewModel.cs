using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>How a test went: what happened at the top, the steps, and what VERA saw at the step that is picked.</summary>
public sealed class ResultViewModel : SavablePage, ITestPage
{
    private readonly AppViewModel _app;
    private readonly ITestSession? _ranIn;
    private readonly string? _note;
    private PastTest _test;
    private ITestSession? _session;
    private StepLine? _selected;
    private string? _notice;
    private bool _showsTalk;
    private PastTest? _lastRun;
    private string? _before;
    private Task? _comparing;

    /// <param name="session">The test that just ran; null for one from the past.</param>
    /// <param name="notice">Something the tester should know besides the result.</param>
    /// <param name="note"><see cref="TestPlan.Note"/> of the test that just ran, whose first steps are still the first ones here.</param>
    public ResultViewModel(AppViewModel app, PastTest test, ITestSession? session, string? notice = null, string? note = null)
        : base(app)
    {
        (_app, _test, _session, _ranIn, _notice, _note) = (app, test, session, session, notice, note);
        Ending = EndingOf.Test(test);
        Steps = [.. test.Steps.Select((step, i) => Line(i + 1, step))];

        Understood = test.Sheet is { } sheet ? new UnderstoodViewModel(sheet, test.Steps) : null;

        // The step everyone asks about first: the one that went wrong, else the last one that ran.
        Selected = Steps.FirstOrDefault(s => s.State is StepState.Problem or StepState.Unfinished) ?? Steps.LastOrDefault(s => s.State != StepState.Waiting);
    }

    /// <summary>Opened from the past tests.</summary>
    public bool IsPast => _session is null;

    /// <summary>A run of a row that couldn't be written is opened like a past one, but isn't among them.</summary>
    internal bool IsInPastTests => IsPast && _test.File is not null;

    /// <summary>It is in the past tests, or the tester saved it.</summary>
    internal bool IsKept => _test.File is not null || !Keeper.IsUnsaved(Snapshot());

    public Ending Ending { get; }

    /// <summary>The run that this page shows.</summary>
    internal PastTest Run => _test;

    public string Name => _test.Name;

    public string AppName => Words.AppName(_test.App);

    public string Headline => EndingOf.Headline(Ending);

    public string Details => EndingOf.Details(_test);

    /// <summary>Names the steps of a passed test that needed another way; null when there are none.</summary>
    public string? WorthALook => Ending != Ending.Passed ? null : Steps.Where(s => s.Detour is not null).Select(s => $"{s.Number}").ToList() switch
    {
        [] => null,
        [var one] => $"Worth a look: step {one} didn't go as planned.",
        [.. var others, var last] => $"Worth a look: steps {string.Join(", ", others)} and {last} didn't go as planned.",
    };

    /// <summary>What the test was about and which conditions were met; null when the model didn't say.</summary>
    public UnderstoodViewModel? Understood { get; }

    public IReadOnlyList<StepLine> Steps { get; }

    public StepLine? Selected
    {
        get => _selected;
        set
        {
            var before = _selected;
            if (Set(ref _selected, value))
            {
                before?.IsChosen = false;
                value?.IsChosen = true;
                Raise(nameof(Picture));
                Raise(nameof(HasNoPicture));
            }
        }
    }

    /// <summary>Null when there is none, or it was deleted since.</summary>
    public string? Picture => Selected?.Picture is { } path && File.Exists(path) ? path : null;

    public bool HasNoPicture => Picture is null;

    /// <summary>What the tester and VERA said, from the first question to the result.</summary>
    public IReadOnlyList<TalkLine> Talk => _test.Talk ?? [];

    public bool HasTalk => Talk.Count > 0;

    /// <summary>In place of the steps and the picture.</summary>
    public bool ShowsTalk
    {
        get => _showsTalk;
        private set
        {
            if (Set(ref _showsTalk, value))
            {
                Raise(nameof(TalkButton));
            }
        }
    }

    public string TalkButton => ShowsTalk ? "See the steps" : "See the conversation";

    public Command TalkCommand => field ??= new Command(() => ShowsTalk = !ShowsTalk);

    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    /// <summary>How the same test went the time before; null when it didn't run before, or the tester stopped this one.</summary>
    public string? Before
    {
        get => _before;
        private set => Set(ref _before, value);
    }

    /// <summary>Opens the run that <see cref="Before"/> is about, as the past tests do.</summary>
    public Command SeeBeforeCommand => field ??= new Command(() =>
    {
        var past = _app.Vera.Past;
        if (past.Find(_lastRun?.File) is { } last)
        {
            _app.Show(new ResultViewModel(_app, last, session: null));
        }
        else if (File.Exists(_lastRun?.File))
        {
            Notice = "The past test can't be read right now. Try again in a moment.";
        }
        else
        {
            (Notice, Before) = (SavedOpener.Gone, null);
        }
    });

    /// <summary>Done once <see cref="Before"/> is known.</summary>
    internal Task Comparing => _comparing ?? Task.CompletedTask;

    /// <summary>Done once the past tests are read for <see cref="Before"/>: until then one of their files can be open.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    /// <summary>Looks for the run before, when the page is shown. The past tests are read once.</summary>
    internal void Compare() => _comparing ??= _test.StoppedByTester ? Task.CompletedTask : CompareAsync();

    private async Task CompareAsync()
    {
        var (test, past) = (_test, _app.Vera.Past);
        var reading = Task.Run(() =>
        {
            try
            {
                return LastTime.Find(test, past.List());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
        Reading = reading;
        var last = await reading;
        _app.Post(() =>
        {
            if (_app.Page != this)
            {
                // Read again when the tester comes back.
                _comparing = null;
            }
            else if (last is not null)
            {
                (_lastRun, Before) = (last, LastTime.Say(test, last));
            }
        });
    }

    /// <summary>Right away after a test; a past one shows its steps first, since the app may be somewhere else by now.</summary>
    public Command RunAgainCommand => field ??= new Command(async () =>
    {
        _session = _session is null ? null : await _app.StillOpenAsync(_session);
        if (_session is not null && Plan() is { } plan)
        {
            _app.Keeper.LeaveNewer(_test);
            _app.Talk.Tester("Run the test again.");
            _app.RunTest(_session, Name, plan);
        }
        else
        {
            Notice = await PastTestsViewModel.RunAgainAsync(_app, _test);
        }
    });

    public Command ChangeStepsCommand => field ??= new Command(async () =>
    {
        if (_session is not null && Plan() is { } plan)
        {
            _app.GoOn(_test, _app.Talk, new StepsViewModel(_app, _session, Name, plan));
        }
        else
        {
            Notice = await PastTestsViewModel.RunAgainAsync(_app, _test);
        }
    });

    /// <summary>Asks only when another test is being made: this one is kept in the past tests.</summary>
    public Command NewTestCommand => field ??= new Command(_app.NewTestAsync);

    /// <summary>This test as one file to share.</summary>
    public ReportViewModel Report => field ??= new ReportViewModel(_app, () => (Now.Shown, _test.When), () => ([Now], []));

    async Task<ObservableObject> ITestPage.WithNewSettingsAsync()
    {
        _session = _session is null ? null : await _app.Vera.OpenAsync(_session.App);
        return this;
    }

    // One from the past isn't the test being made, which has its own.
    private protected override TestKeeper Keeper => IsPast ? (field ??= OwnKeeper()) : base.Keeper;

    private protected override PastTest? Ran => _test;

    public override SavedTest Snapshot() => TestKeeper.Of(_test) with { Note = _note };

    private protected override string? OwnName => Now is { Named: true } run ? run.Title : null;

    // Read again: the tester can have named the run since this page opened.
    private PastTest Now => _app.Vera.Past.Find(_test.File) ?? _test;

    private TestKeeper OwnKeeper()
    {
        var keeper = new TestKeeper(_app.Vera.Saved);
        keeper.Begin(_test);
        return keeper;
    }

    // So the past tests know which saved test this run belongs to.
    private protected override void Saved(SavedTest test)
    {
        // Read again: a star or a name given in the past tests meanwhile has to stay.
        var past = _app.Vera.Past;
        if (past.Find(_test.File) is not { } now)
        {
            // Not in the past tests, or deleted or held right now: the test is saved all the same.
            _test = _test with { SavedId = test.Id, Title = _test.Named ? _test.Title : test.Name };
            return;
        }

        // A name the tester gave this run stays; else it is listed as the saved test is.
        var title = now.Named ? now.Title : test.Name;
        _test = _test with { SavedId = test.Id, Title = title, Named = now.Named, Starred = now.Starred };
        try
        {
            past.Update(now with { SavedId = test.Id, Title = title });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The run was deleted meanwhile, or can't be written.
        }
    }

    private StepLine Line(int number, PastStep step)
    {
        var line = new StepLine(number, step.Text, choose: s => Selected = s)
        {
            State = Enum.TryParse<StepOutcome>(step.Outcome, out var outcome) ? StepLine.Of(outcome) : StepState.Waiting,
            Message = step.Message ?? (step.Outcome is null ? "Not run" : null),
            Detour = step.Detour,
            Picture = step.Screenshot,
        };
        line.Show(step.Parts?.Select(Known).OfType<StepPart>().ToList());
        return line;
    }

    // Null for a part only another version of VERA knows.
    private static StepPart? Known(PastPart part) =>
        Enum.TryParse<StepPartKind>(part.Kind, out var kind) && Enum.IsDefined(kind) && Enum.TryParse<PartState>(part.State, out var state) && Enum.IsDefined(state)
            ? new StepPart(kind, state, part.Text) { Note = part.Note } : null;

    // Every step VERA ended up with, also those it wrote on the way. When there are more to write, only the session that wrote these knows how the test goes on.
    private TestPlan? Plan() => _test.Commands() is { } steps && (!_test.Unfinished || _session == _ranIn)
        ? new TestPlan(steps, LookAgain: _test.Unfinished, _test.ProposedByVera, _test.Sheet) { Note = _note } : null;
}
