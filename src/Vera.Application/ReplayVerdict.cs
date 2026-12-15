using Vera.Core;
using Vera.Replay;

namespace Vera.Application;

/// <summary>
/// What the replays of a failed run show (#36). A replay repeats the AI's picks, so it can't tell a real bug from the AI's mistake:
/// failing again the same way only means the failure is reproducible; the boxed screenshots show whether VERA used the right elements.
/// </summary>
public static class ReplayVerdict
{
    /// <returns>The verdict in one sentence; null with no replays, or when the first run didn't fail.</returns>
    public static string? Of(RunRecord first, IReadOnlyList<StepRunResult> replays)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(replays);
        if (replays.Count == 0 || first.Verdict != nameof(Verdict.Failed))
        {
            return null;
        }

        var failedAt = first.Steps.Last(s => s.Outcome is not null).Number;
        var n = replays.Count;
        var passed = replays.Count(r => r.Verdict == Verdict.Passed);
        var same = replays.Count(r => r.Verdict == Verdict.Failed && r.Steps[^1].Number == failedAt);
        var unfinished = replays.Where(r => r.Verdict == Verdict.Inconclusive).ToList();
        var elsewhere = n - passed - same - unfinished.Count;

        if (passed > 0)
        {
            return $"Passed on replay ({passed} of {n}): the first failure didn't repeat, so the app or its timing may be flaky.";
        }

        if (same == n)
        {
            return $"Fails again the same way ({n} of {n}): reproducible. Check the boxed screenshots to see whether VERA used the right elements.";
        }

        if (unfinished.Count == n)
        {
            return $"The replay couldn't finish: {Why(unfinished[^1])}";
        }

        List<string> others = [];
        if (elsewhere > 0)
        {
            others.Add($"{elsewhere} failed at another step");
        }

        if (unfinished.Count > 0)
        {
            others.Add($"{unfinished.Count} couldn't finish");
        }

        return $"Unclear: {same} of {n} replays failed the same way, {string.Join(" and ", others)}.";
    }

    private static string Why(StepRunResult replay) =>
        replay.StoppedByTester ? "you stopped it."
        : replay.StoppedBy is { } error ? error.Message
        : replay.Steps.Count > 0 ? replay.Steps[^1].Message
        : "it stopped before the first step.";
}
