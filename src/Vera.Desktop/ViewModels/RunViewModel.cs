using System.Collections.ObjectModel;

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

/// <summary>One step of a test that runs or ran.</summary>
public sealed class StepLine(int number, string text) : ObservableObject
{
    private StepState _state;
    private string? _message;

    public int Number { get; } = number;

    public string Text { get; } = text;

    public StepState State
    {
        get => _state;
        set => Set(ref _state, value);
    }

    public string? Message
    {
        get => _message;
        set => Set(ref _message, value);
    }

    /// <summary>What VERA saw at this step, with a box around what it used.</summary>
    public string? Picture { get; set; }

    internal static StepState Of(StepOutcome outcome) => outcome switch
    {
        StepOutcome.Done => StepState.Done,
        StepOutcome.CheckFailed => StepState.Problem,
        _ => StepState.Unfinished,
    };
}

/// <summary>The test while it runs. What VERA is doing can be shown or hidden; the test doesn't care.</summary>
#pragma warning disable CA1001 // The stop holds nothing to let go of: no timer, and the test is over before the screen goes.
public sealed class RunViewModel : ObservableObject, ITestScreen
#pragma warning restore CA1001
{
    private readonly AppViewModel _app;
    private readonly ITestSession _session;
    private readonly TestPlan _plan;
    private readonly CancellationTokenSource _stop = new();
    private StepLine? _current;
    private string _activity = "Starting…";
    private string? _picture;
    private bool _showsDetails;
    private bool _canPressEsc;

    public RunViewModel(AppViewModel app, ITestSession session, string name, TestPlan plan)
    {
        (_app, _session, _plan, Name) = (app, session, plan, name);
        _showsDetails = app.Vera.Settings.ShowDetails;
        AddSteps(plan.Steps);
    }

    public string Name { get; }

    public RunningAppInfo App => _session.App;

    public ObservableCollection<StepLine> Steps { get; } = [];

    /// <summary>E.g. <c>Step 2 of 3: click Insert</c>.</summary>
    public string Now => _current is { } step ? $"Step {step.Number} of {Steps.Count}: {step.Text}" : $"{Steps.Count} {(Steps.Count == 1 ? "step" : "steps")}";

    /// <summary>What VERA is doing in this step.</summary>
    public string Activity => IsStopping ? "Stopping…" : _session.Waiting ?? _activity;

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

    public bool IsStopping => _stop.IsCancellationRequested;

    public Command DetailsCommand => field ??= new Command(async () =>
    {
        ShowsDetails = !ShowsDetails;
        await _app.Vera.SaveAsync(_app.Vera.Settings with { ShowDetails = ShowsDetails });
    });

    public Command StopCommand => field ??= new Command(Stop, () => !IsStopping);

    public void Stop()
    {
        if (!IsStopping)
        {
            _app.Talk.Tester("Stop.");
        }

        _stop.Cancel();
        Raise(nameof(IsStopping));
        Raise(nameof(Activity));
        StopCommand.Refresh();
    }

    /// <summary>Says again what VERA waits for; the window calls it every second.</summary>
    public void Tick() => Raise(nameof(Activity));

    /// <summary>Runs the test to its end and opens the result.</summary>
    public async Task RunAsync()
    {
        var started = DateTimeOffset.Now;
        TestResult result;
        try
        {
            using var esc = await _app.Vera.WatchEscAsync(() => _app.Post(Stop));
            CanPressEsc = esc is not null;

            // Away from the window's thread, so Stop and the details button always work.
            result = await Task.Run(() => _session.RunAsync(_plan, this, _app.Vera.Settings.AskBeforeRisky, _stop.Token));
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

        var test = new PastTest(
            Name, App.Name, started, result.Verdict.ToString(),
            [.. result.Steps.Select(s => new PastStep(
                s.Step.ToString()!, s.Result?.Outcome.ToString(), s.Result?.Message, FullPath(s.Result?.ScreenshotPath), Saved(s.Result?.Parts)))],
            _plan.ProposedByVera, result.StoppedByTester, result.Problem, Sheet: result.Sheet, Unfinished: result.Unfinished);
        var ended = new ResultViewModel(_app, test, _session);
        _app.Talk.Vera($"{ended.Headline}. {ended.Details}");
        test = test with { Talk = _app.Talk.Lines };
        string? notSaved = null;
        try
        {
            _app.Vera.Past.Save(test);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            notSaved = "This test couldn't be saved, so it won't be in your past tests.";
        }

        _app.Show(new ResultViewModel(_app, test, _session, notSaved));
    }

    void ITestScreen.Activity(StepActivity activity) => _app.Post(() =>
    {
        _activity = Words.Activity(activity.Phase);
        if (activity.Number <= Steps.Count && _current?.Number != activity.Number)
        {
            _current = Steps[activity.Number - 1];
            _current.State = StepState.Running;
            Raise(nameof(Now));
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
        (step.State, step.Message, step.Picture) = (StepLine.Of(result.Outcome), result.Message, FullPath(result.ScreenshotPath));
        Picture = step.Picture ?? Picture;
        Raise(nameof(Progress));
    });

    void ITestScreen.LookingAgain() => _app.Post(() =>
    {
        _activity = "Looking at the app to write the next steps…";
        Raise(nameof(Activity));
    });

    void ITestScreen.MoreSteps(IReadOnlyList<StepCommand> steps)
    {
        _app.Talk.Vera($"I looked at the app again. The next steps:\n{Conversation.Numbered(steps)}");
        _app.Post(() => AddSteps(steps));
    }

    async Task<bool> ITestScreen.AskAsync(string question, CancellationToken ct)
    {
        _app.Talk.Vera(question);
        var yes = await _app.AskAsync(question, ct: ct);
        if (!ct.IsCancellationRequested)
        {
            _app.Talk.Tester(yes ? "Yes." : "No.");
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
        parts?.Select(p => new PastPart(p.Kind.ToString(), p.State.ToString(), p.Text)).ToList();

    // Past tests are opened from another folder too.
    private static string? FullPath(string? path) => path is null ? null : Path.GetFullPath(path);
}
