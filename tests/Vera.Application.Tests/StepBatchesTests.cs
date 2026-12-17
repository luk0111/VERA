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

    private static StepProposal Proposal(bool more, params string[] lines) => new("", [.. lines.Select(l => StepParser.Parse(l)!)], More: more);

    private static StepRunResult Ran(StepProposal batch, StepOutcome last) => new(
        last switch { StepOutcome.Done => Verdict.Passed, StepOutcome.CheckFailed => Verdict.Failed, _ => Verdict.Inconclusive },
        [.. batch.Steps.Select((s, i) => new StepResult(i + 1, s, i == batch.Steps.Count - 1 ? last : StepOutcome.Done, "done", null, TimeSpan.Zero))],
        "runs/steps/" + batch.Steps[0]);
}
