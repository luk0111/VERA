using Vera.Application;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>One thing that has to be true for the test to pass.</summary>
/// <param name="state">Null before the test ran.</param>
public sealed class ConditionLine(string text, ConditionState? state, Action<string>? leaveOut) : ObservableObject
{
    private bool _canLeaveOut;

    public string Text { get; } = text;

    public ConditionState? State { get; } = state;

    /// <summary>Empty before the test ran.</summary>
    public string StateText => State switch
    {
        ConditionState.Met => "Met",
        ConditionState.NotMet => "Not met",
        ConditionState.NotChecked => "Not checked",
        _ => "",
    };

    /// <summary>No step checks it, so the test can't pass with it.</summary>
    public bool CanLeaveOut
    {
        get => _canLeaveOut;
        internal set => Set(ref _canLeaveOut, value);
    }

    public Command LeaveOutCommand => field ??= new Command(() => leaveOut?.Invoke(Text));
}

/// <summary>"What VERA understood": the model's <see cref="TaskSheet"/> above the steps, and in the result with what became of each condition.</summary>
/// <param name="ran">The steps of a test that ran; null before that.</param>
/// <param name="leaveOut">Takes a condition out of the test; null when that is no longer possible.</param>
public sealed class UnderstoodViewModel(TaskSheet sheet, IReadOnlyList<PastStep>? ran = null, Action<string>? leaveOut = null) : ObservableObject
{
    private bool _isNotOpenYet;

    /// <summary>The site the test is about; null when there is none, or when a saved one can't be read, e.g. because it was masked.</summary>
    public string? Site { get; } = TestSite.Read(sheet.Site)?.Host;

    /// <summary>VERA opens the site before the rest of the test. Never in a result.</summary>
    public bool IsNotOpenYet
    {
        get => _isNotOpenYet;
        internal set
        {
            if (Set(ref _isNotOpenYet, value && Site is not null && ran is null))
            {
                Raise(nameof(SpokenSite));
            }
        }
    }

    /// <summary>For a screen reader, in one go.</summary>
    public string SpokenSite => $"Where: {Site}{(IsNotOpenYet ? ", not open yet" : "")}";

    public string Goal => sheet.Goal;

    /// <summary>A saved sheet can be without one.</summary>
    public bool HasGoal => !string.IsNullOrWhiteSpace(Goal);

    /// <summary>The card's first line says whose words these are, unless that is the site.</summary>
    public string GoalLabel => Site is null ? "What VERA understood" : "Goal";

    /// <summary>Null when the model didn't say.</summary>
    public string? StartsFrom => sheet.StartsFrom;

    /// <summary>Which way VERA goes, and why.</summary>
    public string? Way => sheet.Way;

    public IReadOnlyList<ConditionLine> Conditions { get; } = ran is null
        ? [.. sheet.PassesWhen.Select(c => new ConditionLine(c.Text, null, leaveOut))]
        : [.. sheet.After(ran.Select(s => (s.Text, OutcomeOf(s)))).Select(c => new ConditionLine(c.Text, c.State, leaveOut))];

    public bool HasConditions => Conditions.Count > 0;

    public IReadOnlyList<string> Assumed => sheet.Assumed;

    public bool HasAssumed => Assumed.Count > 0;

    // The file may be from another version of VERA.
    private static StepOutcome? OutcomeOf(PastStep step) => Enum.TryParse<StepOutcome>(step.Outcome, out var outcome) ? outcome : null;
}
