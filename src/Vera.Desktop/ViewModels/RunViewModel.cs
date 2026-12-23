using System.Collections.ObjectModel;
using System.Text.RegularExpressions;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

public enum StepState
{
    Waiting,
    Running,
    Done,
    Problem,
    Unfinished,
}

/// <summary>One step of a test that runs or ran. With parts it can be opened, to see what VERA did in it.</summary>
/// <param name="choose">In a list where one step is picked: picks this one, which opens it. Null in a list without a picked step.</param>
public sealed partial class StepLine(int number, string text, Action<StepLine>? choose = null) : ObservableObject
{
    private StepState _state;
    private string? _message;
    private string? _detour;
    private IReadOnlyList<StepPartLine> _parts = [];
    private bool _isChosen;

    // Null until the tester opens or closes it: then only the tester does.
    private bool? _byTester;

    public int Number { get; } = number;

    public string Text { get; } = text;

    public StepState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
            {
                RaiseLook();
            }
        }
    }

    public string? Message
    {
        get => _message;
        set
        {
            if (Set(ref _message, value))
            {
                Raise(nameof(Said));
            }
        }
    }

    /// <summary>What went another way than planned; null when nothing did. The step says it also when it is done and closed.</summary>
    public string? Detour
    {
        get => _detour;
        set => Set(ref _detour, value);
    }

    /// <summary>What VERA saw at this step, with a box around what it used.</summary>
    public string? Picture { get; set; }

    /// <summary>What happens inside the step; empty before it starts, and for a test from before VERA kept this.</summary>
    public IReadOnlyList<StepPartLine> Parts
    {
        get => _parts;
        private set
        {
            if (Set(ref _parts, value))
            {
                Raise(nameof(HasParts));
            }
        }
    }

    public bool HasParts => Parts.Count > 0;

    /// <summary>Its parts are shown: it runs, went wrong or is the picked one, unless the tester opened or closed it.</summary>
    public bool IsOpen => HasParts && (_byTester ?? (IsChosen || State is StepState.Running or StepState.Problem or StepState.Unfinished));

    /// <summary>One small mark per part, in place of the parts themselves.</summary>
    public bool ShowsMarks => HasParts && !IsOpen;

    /// <summary>What is said under the step: of its message only what no part says already. Null when that is nothing.</summary>
    public string? Said => !HasParts ? Message
        : Message is null || State == StepState.Done || DidntArrive ? null
        : NotInParts(Message);

    /// <summary>For a screen reader: the step, how it went, and with parts whether they are shown.</summary>
    public string Spoken => $"{SpokenState}{(!HasParts ? "" : IsOpen ? ", open" : ", closed")}";

    /// <summary>The same where the step can't be opened or closed.</summary>
    public string SpokenState => $"{Number}. {Text}, {StateInWords}";

    /// <summary>What a click does. On an open step that isn't the picked one it only picks it, which shows its picture.</summary>
    public string ToggleTip => !IsOpen ? "Show what VERA did" : OnlyPicks ? "Show what VERA saw" : "Hide what VERA did";

    /// <summary>Opens or closes the step. One that isn't picked yet is picked, which opens it.</summary>
    public Command ToggleCommand => field ??= new Command(() =>
    {
        if (OnlyPicks)
        {
            choose!(this);
            return;
        }

        // A picked step that is opened again is open because it is picked, and closes with another pick.
        _byTester = choose is not null && !IsOpen ? null : !IsOpen;
        RaiseLook();
    });

    /// <summary>The picked step is open, also when the tester had closed it before.</summary>
    internal bool IsChosen
    {
        get => _isChosen;
        set
        {
            if (_isChosen != value)
            {
                _isChosen = value;
                _byTester = value ? null : _byTester;
                RaiseLook();
            }
        }
    }

    /// <summary>Says how far the parts are now, after <see cref="State"/>. Lines that are there already stay, so an open step doesn't flicker.</summary>
    internal void Show(IReadOnlyList<StepPart>? parts)
    {
        if (parts is null)
        {
            return;
        }

        var now = State is StepState.Waiting or StepState.Running ? parts : [.. parts.Select(Ended)];
        if (Parts.Select(p => p.Kind).SequenceEqual(now.Select(p => p.Kind)))
        {
            foreach (var (line, part) in Parts.Zip(now))
            {
                line.Become(part.State, part.Text, part.Note);
            }

            Raise(nameof(Said));
        }
        else
        {
            Parts = [.. now.Select(p => new StepPartLine(p.Kind, p.State, p.Text, p.Note))];
            RaiseLook();
        }
    }

    internal static StepState Of(StepOutcome outcome) => outcome switch
    {
        StepOutcome.Done => StepState.Done,
        StepOutcome.CheckFailed => StepState.Problem,
        _ => StepState.Unfinished,
    };

    // In a step that ended nothing waits or runs any more.
    private static StepPart Ended(StepPart part) => part.State switch
    {
        PartState.Waiting => part with { Text = StepPartLine.NotRun },
        PartState.Running => part with { State = PartState.NotSure },
        _ => part,
    };

    private bool OnlyPicks => choose is not null && !IsChosen;

    // An action was done but didn't get to the site. Its last part says so in other words than the message.
    private bool DidntArrive => Parts.Any(p => p.Kind == StepPartKind.Do) && Parts.Any(p => p is { Kind: StepPartKind.Check, State: PartState.Failed });

    private string StateInWords => State switch
    {
        StepState.Running => "running",
        StepState.Done => "done",
        StepState.Problem => "problem",
        StepState.Unfinished => "couldn't be done",
        _ => "not run",
    };

    private string? NotInParts(string message)
    {
        // A part starts with a capital and may end without a full stop.
        static string Bare(string sentence) => sentence.Trim().TrimEnd('.');
        var inParts = Parts.SelectMany(p => SentenceStart().Split(p.Text)).Select(Bare).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var left = string.Concat(SentenceStart().Split(message).Where(s => !inParts.Contains(Bare(s)))).Trim();
        return left.Length == 0 ? null : left;
    }

    // The dots in a site or a number have no space after them.
    [GeneratedRegex(@"(?<=[.!?…]\s+)(?=\S)")]
    private static partial Regex SentenceStart();

    private void RaiseLook()
    {
        Raise(nameof(IsOpen));
        Raise(nameof(ShowsMarks));
        Raise(nameof(Said));
        Raise(nameof(Spoken));
        Raise(nameof(SpokenState));
        Raise(nameof(ToggleTip));
    }
}

/// <summary>The test while it runs. What VERA is doing can be shown or hidden; the test doesn't care.</summary>
public sealed class RunViewModel : ObservableObject, ITestScreen
{
    private readonly AppViewModel _app;
    private readonly ITestSession _session;
    private readonly TestPlan _plan;
    private readonly Conversation _talk;

    // The saved test that runs in a row; null for the test being made, which the keeper knows.
    private readonly SavedTest? _saved;
    private StepLine? _current;
    private string? _activity = "Starting…";
    private string? _picture;
    private bool _showsDetails;
    private bool _canPressEsc;

    public RunViewModel(AppViewModel app, ITestSession session, string name, TestPlan plan)
        : this(app, session, name, plan, new Running(app), app.Talk)
    {
    }

    /// <summary>One test of a row, as it is saved. It has nothing to do with the test being made.</summary>
    /// <param name="steps">Of <paramref name="saved"/>, read.</param>
    /// <param name="row">The whole row: Stop stops all of it.</param>
    internal RunViewModel(AppViewModel app, ITestSession session, SavedTest saved, IReadOnlyList<StepCommand> steps, Running row)
        : this(
            app, session, AppViewModel.TaskOf(saved), new TestPlan(steps, LookAgain: false, saved.ProposedByVera, saved.Sheet) { Note = saved.Note },
            row, new Conversation(saved.Talk))
    {
        _saved = saved;
        _talk.Tester(Conversation.RunTheTest(saved.LeftOut));
    }

    private RunViewModel(AppViewModel app, ITestSession session, string name, TestPlan plan, Running running, Conversation talk)
    {
        (_app, _session, _plan, _talk, Name, Running) = (app, session, plan, talk, name, running);
        _showsDetails = app.Vera.Settings.ShowDetails;
        AddSteps(plan.Steps);
        running.Stopping += OnStopping;
    }

    /// <summary>For a test of a row that is over and no longer shows: a later stop is nothing to it.</summary>
    internal void Unfollow() => Running.Stopping -= OnStopping;

    public string Name { get; }

    /// <summary>e.g. <c>Test 2 of 3</c>; null when it runs alone.</summary>
    public string? InRow { get; init; }

    public RunningAppInfo App => _session.App;

    public ObservableCollection<StepLine> Steps { get; } = [];

    /// <summary>The step VERA is on. Between two steps still the last one, so the window doesn't jump; null before the first.</summary>
    public StepLine? Current
    {
        get => _current;
        private set
        {
            if (Set(ref _current, value))
            {
                Raise(nameof(ShowsCurrent));
                Raise(nameof(Now));
            }
        }
    }

    /// <summary>Without details, the step VERA is on is all that shows of the steps.</summary>
    public bool ShowsCurrent => !ShowsDetails && Current is not null;

    /// <summary>E.g. <c>Step 2 of 3</c>, with details also what it is: in a long list the step itself can be out of sight.</summary>
    public string Now => Current is not { } step ? $"{Steps.Count} {(Steps.Count == 1 ? "step" : "steps")}"
        : ShowsDetails ? $"Step {step.Number} of {Steps.Count}: {step.Text}"
        : $"Step {step.Number} of {Steps.Count}";

    /// <summary>What VERA is doing, when no part of the step says it; else null.</summary>
    public string? Activity => IsStopping ? "Stopping…" : Words.Waiting(_session.Waiting) ?? _activity;

    public double Progress => Steps.Count == 0 ? 0 : 100.0 * Steps.Count(s => s.State == StepState.Done) / Steps.Count;

    public string? Picture
    {
        get => _picture;
        private set
        {
            if (Set(ref _picture, value))
            {
                Raise(nameof(HasNoPicture));
            }
        }
    }

    public bool HasNoPicture => Picture is null;

    public bool ShowsDetails
    {
        get => _showsDetails;
        private set
        {
            if (Set(ref _showsDetails, value))
            {
                Raise(nameof(DetailsButton));
                Raise(nameof(ShowsCurrent));
                Raise(nameof(Now));
            }
        }
    }

    public string DetailsButton => ShowsDetails ? "Hide what VERA is doing" : "See what VERA is doing";

    /// <summary>Esc stops the test wherever it is pressed.</summary>
    public bool CanPressEsc
    {
        get => _canPressEsc;
        private set => Set(ref _canPressEsc, value);
    }

    public bool IsStopping => Running.IsStopping;

    /// <summary>Done when the test is over and in the past tests, and its result is shown. In a row, when all of them are.</summary>
    public Task Ended => Running.Ended;

    /// <summary>This test, or the row it is in.</summary>
    internal Running Running { get; }

    public Command DetailsCommand => field ??= new Command(async () =>
    {
        ShowsDetails = !ShowsDetails;
        await _app.Vera.SaveAsync(_app.Vera.Settings with { ShowDetails = ShowsDetails });
    });

    public Command StopCommand => field ??= new Command(Stop, () => !IsStopping);

    public void Stop() => Running.Stop();

    /// <summary>What the X of the window over the app asks. In a row it stops all of them.</summary>
    internal Task<bool> AskToStopAsync() => Running.AskToStopAsync(InRow is null ? "Stop the test?" : "Stop the tests?", "Stop");

    /// <summary>Says again what VERA waits for; the window calls it every second.</summary>
    public void Tick() => Raise(nameof(Activity));

    /// <summary>Runs the test to its end and opens the result.</summary>
    public async Task RunAsync()
    {
        var (test, notSaved) = await RunToEndAsync();
        var result = new ResultViewModel(_app, test, _session, notSaved, _plan.Note);
        _app.Show(result);

        // Only now: the window that floated over the app is gone. A tester who stopped the test, or closes VERA, knows.
        if (!IsStopping)
        {
            _app.TellDone(result.Headline, $"{result.AppName} · {test.Shown}");
        }

        await Running.EndAsync();
    }

    /// <summary>Runs the test to its end and writes it to the past tests.</summary>
    /// <returns>The run, and why it isn't in the past tests; null when it is.</returns>
    internal async Task<(PastTest Test, string? NotSaved)> RunToEndAsync()
    {
        var started = DateTimeOffset.Now;
        TestResult result;
        try
        {
            CanPressEsc = await Running.WatchEscAsync();

            // Also when notifications are off: they may have been on a moment ago. After Esc works, because this can take some seconds.
            await _app.Vera.ClearNoticeAsync(Running.Stopped);

            // Away from the window's thread, so Stop and the details button always work.
            result = await Task.Run(() => _session.RunAsync(_plan, this, _app.Vera.Settings.AskBeforeRisky, Running.Stopped));
        }
#pragma warning disable CA1031 // Without a result VERA's own window would never come back.
        catch (Exception e)
#pragma warning restore CA1031
        {
            result = new TestResult(
                Verdict.Inconclusive, IsStopping, [.. _plan.Steps.Select(s => new TestStep(s, null))], IsStopping ? null : ModelErrors.Describe(e, _app.Vera.Model))
            {
                Sheet = _plan.Sheet,
                Unfinished = _plan.LookAgain,
            };
        }

        // Steps VERA wrote on the way stay VERA's, also after ones the tester changed, so RiskRules.NeverDo applies when they run again.
        var proposed = _plan.ProposedByVera || !_plan.Steps.Take(result.Steps.Count).SequenceEqual(result.Steps.Select(s => s.Step));
        var test = new PastTest(
            Name, App.Name, started, result.Verdict.ToString(),
            [.. result.Steps.Select(s => new PastStep(
                s.Step.ToString()!, s.Result?.Outcome.ToString(), s.Result?.Message, FullPath(s.Result?.ScreenshotPath), Saved(s.Result?.Parts)) { Detour = s.Result?.Detour, Replaced = s.Replaced })],
            proposed, result.StoppedByTester, result.Problem, Sheet: result.Sheet, Unfinished: result.Unfinished)
        {
            SavedId = _saved is null ? _app.Keeper.SavedId : _saved.Id,
            Title = _saved is null ? _app.Keeper.SavedName : _saved.Name,
        };
        var ended = new ResultViewModel(_app, test, _session);
        _talk.Vera($"{ended.Headline}. {ended.Details}{(ended.WorthALook is { } look ? $" {look}" : "")}");
        test = test with { Talk = _talk.Lines };
        try
        {
            return (_app.Vera.Past.Save(test), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Running.CouldntBeKept = true;
            return (test, "This test couldn't be saved, so it won't be in your past tests.");
        }
    }

    private void OnStopping(object? sender, EventArgs e)
    {
        _talk.Tester("Stop.");
        Raise(nameof(IsStopping));
        Raise(nameof(Activity));
        StopCommand.Refresh();
    }

    void ITestScreen.Activity(StepActivity activity) => _app.Post(() =>
    {
        // The parts of the step say it.
        _activity = null;
        if (activity.Number <= Steps.Count)
        {
            var step = Steps[activity.Number - 1];
            if (step != Current)
            {
                step.State = StepState.Running;
            }

            // With its parts, so it is never drawn without them.
            step.Show(activity.Parts);
            Current = step;
        }

        Raise(nameof(Activity));
    });

    void ITestScreen.Finished(StepResult result) => _app.Post(() =>
    {
        if (result.Number > Steps.Count)
        {
            return;
        }

        var step = Steps[result.Number - 1];
        (step.State, step.Message, step.Detour, step.Picture) = (StepLine.Of(result.Outcome), result.Message, result.Detour, FullPath(result.ScreenshotPath));
        step.Show(result.Parts);
        Picture = step.Picture ?? Picture;
        Raise(nameof(Progress));
    });

    void ITestScreen.LookingAgain() => _app.Post(() =>
    {
        _activity = "Looking at the app for the next steps…";
        Raise(nameof(Activity));
    });

    void ITestScreen.AnotherWay(int failed)
    {
        _talk.Vera($"Step {failed} couldn't be done, so I try another way.");
        _app.Post(() =>
        {
            while (Steps.Count > failed)
            {
                Steps.RemoveAt(Steps.Count - 1);
            }
        });
    }

    void ITestScreen.MoreSteps(IReadOnlyList<StepCommand> steps)
    {
        _talk.Vera($"I looked at the app again. The next steps:\n{Conversation.Numbered(steps)}");
        _app.Post(() => AddSteps(steps));
    }

    async Task<bool> ITestScreen.AskAsync(string question, CancellationToken ct)
    {
        _talk.Vera(question);
        if (!ct.IsCancellationRequested)
        {
            _app.Post(_app.CallTester);
        }

        var yes = await _app.AskAsync(question, ct: ct);
        if (!ct.IsCancellationRequested)
        {
            _talk.Tester(yes ? "Yes." : "No.");
        }

        return yes;
    }

    private void AddSteps(IReadOnlyList<StepCommand> steps)
    {
        foreach (var step in steps)
        {
            Steps.Add(new StepLine(Steps.Count + 1, step.ToString()!));
        }

        Raise(nameof(Now));
        Raise(nameof(Progress));
    }

    private static List<PastPart>? Saved(IReadOnlyList<StepPart>? parts) =>
        parts?.Select(p => new PastPart(p.Kind.ToString(), p.State.ToString(), p.Text) { Note = p.Note }).ToList();

    // Past tests are opened from another folder too.
    private static string? FullPath(string? path) => path is null ? null : Path.GetFullPath(path);
}
