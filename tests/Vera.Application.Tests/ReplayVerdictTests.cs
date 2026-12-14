using Vera.Core;
using Vera.Replay;

namespace Vera.Application.Tests;

/// <summary>What the replays of a failed run show (#146). A replay repeats the AI's picks, so it can say "reproducible" or "flaky", never "real bug".</summary>
public sealed class ReplayVerdictTests
{
    // The first run failed its check at step 2.
    private static readonly RunRecord First = new("Shop", "Shop", DateTimeOffset.Now, "Failed",
    [
        new StepRecord(1, "click the search button", "Done", "clicked", [], null),
        new StepRecord(2, "expect the results", "CheckFailed", "I can't find it.", [], null),
    ]);

    [Fact]
    public void Failing_again_at_the_same_step_every_time_is_reproducible() =>
        ReplayVerdict.Of(First, [FailedAt(2), FailedAt(2), FailedAt(2)])
            .ShouldBe("Fails again the same way (3 of 3): reproducible. Check the boxed screenshots to see whether VERA used the right elements.");

    [Fact]
    public void Any_pass_means_the_failure_did_not_repeat() =>
        ReplayVerdict.Of(First, [FailedAt(2), Passed()])
            .ShouldBe("Passed on replay (1 of 2): the first failure didn't repeat, so the app or its timing may be flaky.");

    [Fact]
    public void Replays_that_could_not_finish_say_why() =>
        ReplayVerdict.Of(First, [NotDone("I can't find \"the search button\" on this screen. The button \"Search\" the first run used isn't there.")])
            .ShouldBe("The replay couldn't finish: I can't find \"the search button\" on this screen. The button \"Search\" the first run used isn't there.");

    [Fact]
    public void Mixed_replays_are_unclear() =>
        ReplayVerdict.Of(First, [FailedAt(2), FailedAt(1), NotDone("Gone.")])
            .ShouldBe("Unclear: 1 of 3 replays failed the same way, 1 failed at another step and 1 couldn't finish.");

    [Fact]
    public void Nothing_is_said_without_replays_or_for_a_run_that_did_not_fail()
    {
        ReplayVerdict.Of(First, []).ShouldBeNull();
        ReplayVerdict.Of(First with { Verdict = "Passed" }, [Passed()]).ShouldBeNull();
    }

    private static StepRunResult Passed() => new(Verdict.Passed, [Step(1, StepOutcome.Done), Step(2, StepOutcome.Done)], "f", null, false);

    private static StepRunResult FailedAt(int number) =>
        new(Verdict.Failed, [.. Enumerable.Range(1, number).Select(n => Step(n, n == number ? StepOutcome.CheckFailed : StepOutcome.Done))], "f", null, false);

    private static StepRunResult NotDone(string message) => new(Verdict.Inconclusive, [Step(1, StepOutcome.NotDone, message)], "f", null, false);

    private static StepResult Step(int number, StepOutcome outcome, string message = "ok") =>
        new(number, StepParser.Parse("click the search button")!, outcome, message, null, TimeSpan.Zero);
}
