using Vera.Core;

namespace Vera.Application.Tests;

/// <summary>A test that looks at the app again between batches of steps (#105), without any screen.</summary>
public sealed class StepBatchesTests
{
    private static readonly StepProposal Open = Proposal(more: true, "click Insert");
    private static readonly StepProposal Check = Proposal(more: false, "expect the rectangle");

    private readonly IBatchHost _host = Substitute.For<IBatchHost>();

    public StepBatchesTests()
    {
        _host.RunAsync(Arg.Any<StepProposal>(), Arg.Any<CancellationToken>()).Returns(call => Ran(call.Arg<StepProposal>(), StepOutcome.Done));
        _host.ReadAppAsync(Arg.Any<CancellationToken>()).Returns(true);
        _host.AskNextAsync(Arg.Any<CancellationToken>()).Returns(Check);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_test_without_look_again_runs_once()
    {
        var result = await StepBatches.RunAsync(Check, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Count.ShouldBe(1);
        await _host.DidNotReceiveWithAnyArgs().ReadAppAsync(Ct);
    }

    [Fact]
    public async Task The_next_steps_come_from_the_app_as_it_is_now()
    {
        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Select(s => s.ToString()).ShouldBe(["click Insert", "expect the rectangle"]);
        result.Results.Count.ShouldBe(2);
        result.Folders.Count.ShouldBe(2);
        result.More.ShouldBeFalse();
        Received.InOrder(() =>
        {
            _host.RunAsync(Open, Arg.Any<CancellationToken>());
            _host.ReadAppAsync(Arg.Any<CancellationToken>());
            _host.AskNextAsync(Arg.Any<CancellationToken>());
            _host.ShowNext(Check);
            _host.RunAsync(Check, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task A_failed_batch_ends_the_test()
    {
        _host.RunAsync(Open, Arg.Any<CancellationToken>()).Returns(Ran(Open, StepOutcome.CheckFailed));

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Problem.ShouldBeNull();
        await _host.DidNotReceiveWithAnyArgs().AskNextAsync(Ct);
    }

    [Fact]
    public async Task A_model_that_keeps_looking_is_stopped()
    {
        _host.AskNextAsync(Arg.Any<CancellationToken>()).Returns(Open);

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.Count.ShouldBe(ChatSession.MaxBatches);
        result.More.ShouldBeTrue();
        result.Problem.ShouldBe($"VERA stopped after {ChatSession.MaxBatches} rounds of steps.");
    }

    [Fact]
    public async Task A_window_that_cant_be_read_again_is_not_a_pass()
    {
        _host.ReadAppAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.StoppedByTester.ShouldBeFalse();
    }

    [Fact]
    public async Task Next_steps_that_cant_be_used_are_not_a_pass()
    {
        _host.AskNextAsync(Arg.Any<CancellationToken>()).Returns(new StepProposal("", [], "the list of steps was empty."));

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("VERA's next steps can't be used: the list of steps was empty.");
    }

    [Fact]
    public async Task Risky_next_steps_wait_for_the_tester()
    {
        var risky = Proposal(more: false, "click Save", "click Delete");
        _host.AskNextAsync(Arg.Any<CancellationToken>()).Returns(risky);
        _host.ApproveAsync(risky, Arg.Any<IReadOnlyList<int>>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        await _host.Received(1).ApproveAsync(risky, Arg.Is<IReadOnlyList<int>>(n => string.Join(",", n) == "1,2"), Arg.Any<CancellationToken>());
        await _host.DidNotReceive().RunAsync(risky, Arg.Any<CancellationToken>());
        result.StoppedByTester.ShouldBeTrue();
        result.Verdict.ShouldBe(Verdict.Inconclusive);
    }

    [Fact]
    public async Task A_stop_between_batches_is_the_testers()
    {
        using var stop = new CancellationTokenSource();
        _host.ReadAppAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            stop.Cancel();
            return false;
        });

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Problem.ShouldBe("Stopped by you.");
    }

    [Fact]
    public async Task A_run_that_cant_start_has_no_steps()
    {
        _host.RunAsync(Open, Arg.Any<CancellationToken>()).Returns((StepRunResult?)null);

        var result = await StepBatches.RunAsync(Open, _host, RiskRules.Default, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldBeEmpty();
        result.Folders.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_step_that_cant_be_done_gets_another_way_once()
    {
        var plan = Proposal(more: false, "click Insert", "click Shapes", "expect the rectangle");
        var other = Proposal(more: false, "right click the page", "expect the rectangle");
        _host.RunAsync(plan, Arg.Any<CancellationToken>()).Returns(Missing(plan, at: 2));
        _host.AskOtherWayAsync(plan.Steps[1], 2, Arg.Any<CancellationToken>()).Returns(other);

        var result = await StepBatches.RunAsync(plan, _host, RiskRules.Default, Ct, proposedFor: "Word");

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Select(s => s.ToString()).ShouldBe(["click Insert", "right click the page", "expect the rectangle"]);
        result.Results.Count.ShouldBe(2);
        Received.InOrder(() =>
        {
            _host.RunAsync(plan, Arg.Any<CancellationToken>());
            _host.AskOtherWayAsync(plan.Steps[1], 2, Arg.Any<CancellationToken>());
            _host.ShowNext(other);
            _host.RunAsync(other, Arg.Any<CancellationToken>());
        });

        // Not a second time.
        _host.RunAsync(other, Arg.Any<CancellationToken>()).Returns(Missing(other, at: 1));
        _host.ClearReceivedCalls();
        (await StepBatches.RunAsync(plan, _host, RiskRules.Default, Ct, proposedFor: "Word")).Verdict.ShouldBe(Verdict.Inconclusive);
        await _host.ReceivedWithAnyArgs(1).AskOtherWayAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Without_new_steps_the_test_ends_as_before()
    {
        var plan = Proposal(more: false, "click Insert", "click Shapes", "expect the rectangle");
        _host.RunAsync(plan, Arg.Any<CancellationToken>()).Returns(Missing(plan, at: 2));
        _host.AskOtherWayAsync(Arg.Any<StepCommand>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns((StepProposal?)null);

        var result = await StepBatches.RunAsync(plan, _host, RiskRules.Default, Ct, proposedFor: "Word");

        (result.Verdict, result.Problem, result.StoppedByTester, result.Steps.Count).ShouldBe((Verdict.Inconclusive, null, false, 3));
        _host.DidNotReceiveWithAnyArgs().ShowNext(default!);
    }

    [Theory]
    [InlineData(StepOutcome.CheckFailed)]
    [InlineData(StepOutcome.NotDone)] // Not because of its element, e.g. a click the tester refused.
    public async Task Another_problem_never_gets_another_way(StepOutcome outcome)
    {
        _host.RunAsync(Check, Arg.Any<CancellationToken>()).Returns(Ran(Check, outcome));

        await StepBatches.RunAsync(Check, _host, RiskRules.Default, Ct, proposedFor: "Word");

        await _host.DidNotReceiveWithAnyArgs().AskOtherWayAsync(default!, default, Ct);
    }

    [Fact]
    public async Task The_testers_own_steps_never_get_another_way()
    {
        var plan = Proposal(more: false, "click Shapes");
        _host.RunAsync(plan, Arg.Any<CancellationToken>()).Returns(Missing(plan, at: 1));

        await StepBatches.RunAsync(plan, _host, RiskRules.Default, Ct);

        await _host.DidNotReceiveWithAnyArgs().AskOtherWayAsync(default!, default, Ct);
    }

    // What was sent, deleted or typed can't be taken back, and another way could do it twice.
    [Theory]
    [InlineData("Shop", "click Delete", false)]
    [InlineData("Shop", "press enter", false)]
    [InlineData("Shop", "type \"{{secret:pw}}\" into the box", false)]
    [InlineData("Shop", "click the bin", false, "Delete all")]
    [InlineData("Shop", "click the tab", true, "Reports")]
    [InlineData("chrome", "type \"wikipedia.org\" into the address bar|press enter", true)] // Only opens a site.
    [InlineData("chrome", "type \"wikipedia.org\" into the address bar|press enter|press enter", false)]
    public async Task After_a_risky_step_there_is_no_other_way(string app, string before, bool asks, string? clicked = null)
    {
        var plan = Proposal(more: true, [.. before.Split('|')]);
        var next = Proposal(more: false, "click Shapes");
        var ran = Ran(plan, StepOutcome.Done);
        var found = clicked is null ? null : new[] { new ElementLookup("it", new UiElement(3, "Button", clicked, new ScreenRect(0, 0, 9, 9), true, ""), "") };
        _host.RunAsync(plan, Arg.Any<CancellationToken>()).Returns(ran with { Steps = [.. ran.Steps.Select(s => s with { Found = found })] });
        _host.AskNextAsync(Arg.Any<CancellationToken>()).Returns(next);
        _host.RunAsync(next, Arg.Any<CancellationToken>()).Returns(Missing(next, at: 1));

        await StepBatches.RunAsync(plan, _host, RiskRules.Default, Ct, proposedFor: app);

        await _host.ReceivedWithAnyArgs(asks ? 1 : 0).AskOtherWayAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Risky_steps_of_another_way_wait_for_the_tester()
    {
        var plan = Proposal(more: false, "click Shapes");
        var risky = Proposal(more: false, "click Delete");
        _host.RunAsync(plan, Arg.Any<CancellationToken>()).Returns(Missing(plan, at: 1));
        _host.AskOtherWayAsync(Arg.Any<StepCommand>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(risky);
        _host.ApproveAsync(risky, Arg.Any<IReadOnlyList<int>>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await StepBatches.RunAsync(plan, _host, RiskRules.Default, Ct, proposedFor: "Word");

        result.StoppedByTester.ShouldBeTrue();
        await _host.DidNotReceive().RunAsync(risky, Arg.Any<CancellationToken>());
    }

    // The run ended at this step, whose element isn't there.
    private static StepRunResult Missing(StepProposal batch, int at) => new(
        Verdict.Inconclusive,
        [.. batch.Steps.Take(at).Select((s, i) => new StepResult(i + 1, s, i + 1 == at ? StepOutcome.NotDone : StepOutcome.Done, "I can't find it", null, TimeSpan.Zero) { CouldTryAnotherWay = i + 1 == at })],
        "runs/steps/" + batch.Steps[0]);

    private static StepProposal Proposal(bool more, params string[] lines) => new("", [.. lines.Select(l => StepParser.Parse(l)!)], More: more);

    private static StepRunResult Ran(StepProposal batch, StepOutcome last) => new(
        last switch { StepOutcome.Done => Verdict.Passed, StepOutcome.CheckFailed => Verdict.Failed, _ => Verdict.Inconclusive },
        [.. batch.Steps.Select((s, i) => new StepResult(i + 1, s, i == batch.Steps.Count - 1 ? last : StepOutcome.Done, "done", null, TimeSpan.Zero))],
        "runs/steps/" + batch.Steps[0]);
}
