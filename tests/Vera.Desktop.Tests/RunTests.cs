using Vera.Application;
using Vera.Core;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>The screen while a test runs, and the result after it.</summary>
public sealed class RunTests : IDisposable
{
    private static readonly TestPlan Plan = new(FakeSession.Steps("click Insert", "click Delete", "expect the rectangle"), LookAgain: false, ProposedByVera: true);

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;
    private readonly TaskCompletionSource _goOn = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public RunTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task The_current_step_and_the_progress_are_shown()
    {
        var run = await StartAsync(screen =>
        {
            screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Reading));
            screen.Finished(FakeSession.Done(1, Plan.Steps[0], "/made-up/01.png"));
            screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding));
        });

        run.Now.ShouldBe("Step 2 of 3: click Delete");
        run.Activity.ShouldBe("Finding it on the screen…");
        run.Progress.ShouldBe(100.0 / 3, 0.01);
        run.Steps.Select(s => s.State).ShouldBe([StepState.Done, StepState.Running, StepState.Waiting]);
        run.Picture.ShouldEndWith("01.png");
    }

    [Fact]
    public async Task Details_are_hidden_first_and_the_choice_is_remembered()
    {
        var run = await StartAsync();
        run.ShowsDetails.ShouldBeFalse();
        run.DetailsButton.ShouldBe("See what VERA is doing");

        await run.DetailsCommand.RunAsync();

        run.ShowsDetails.ShouldBeTrue();
        run.DetailsButton.ShouldBe("Hide what VERA is doing");
        _vera.Settings.ShowDetails.ShouldBeTrue();
        run.IsStopping.ShouldBeFalse();
    }

    [Fact]
    public async Task A_busy_model_is_said()
    {
        var run = await StartAsync();

        _vera.Session.Waiting = "The model is busy, trying again in 15 s";

        run.Activity.ShouldBe("The model is busy, trying again in 15 s");
    }

    [Fact]
    public async Task A_risky_step_waits_for_the_tester()
    {
        bool? answer = null;
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            answer = await screen.AskAsync("VERA is about to click button \"Delete\". Go ahead?", ct);
            return FakeSession.Passed(plan);
        };
        _app.RunTest(_vera.Session, "Delete it", Plan);

        await FlowTests.Until(() => _app.HasQuestion);
        _app.Question!.Text.ShouldContain("click button \"Delete\"");
        await _app.Question.NoCommand.RunAsync();

        await FlowTests.Until(() => _app.Page is ResultViewModel);
        answer.ShouldBe(false);
        _app.HasQuestion.ShouldBeFalse();
        _vera.Session.AskedBeforeRisky.ShouldBeTrue();
    }

    [Fact]
    public async Task Stop_takes_an_open_question_away()
    {
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            await screen.AskAsync("Go ahead?", ct);
            return new TestResult(Verdict.Inconclusive, true, [.. plan.Steps.Select(s => new TestStep(s, null))], null);
        };
        _app.RunTest(_vera.Session, "Delete it", Plan);
        await FlowTests.Until(() => _app.HasQuestion);

        _vera.Esc!();

        await FlowTests.Until(() => _app.Page is ResultViewModel);
        _app.HasQuestion.ShouldBeFalse();
        var result = (ResultViewModel)_app.Page!;
        result.Headline.ShouldBe("You stopped the test");
        result.Details.ShouldBe("VERA did 0 of 3 steps before that.");
    }

    [Fact]
    public async Task Steps_VERA_writes_on_the_way_are_added()
    {
        var run = await StartAsync(screen =>
        {
            screen.LookingAgain();
            screen.MoreSteps(FakeSession.Steps("click Shapes"));
            screen.Activity(new StepActivity(4, Plan.Steps[0], StepPhase.Acting));
        });

        run.Now.ShouldBe("Step 4 of 4: click Shapes");
    }

    [Fact]
    public async Task A_found_problem_opens_on_the_step_that_failed()
    {
        var result = await ResultAsync(Verdict.Failed, "The rectangle isn't on the screen.", StepOutcome.Done, StepOutcome.CheckFailed);

        result.Ending.ShouldBe(Ending.Problem);
        result.Headline.ShouldBe("Found a problem");
        result.Details.ShouldBe("The rectangle isn't on the screen.");
        result.Selected!.Number.ShouldBe(2);
        result.Steps[2].Message.ShouldBe("Not run");
    }

    [Fact]
    public async Task A_test_VERA_couldnt_finish_doesnt_blame_the_app()
    {
        var result = await ResultAsync(Verdict.Inconclusive, "Could not reach Gemini.", StepOutcome.Done);

        result.Ending.ShouldBe(Ending.Unfinished);
        result.Details.ShouldBe("Could not reach Gemini. This doesn't mean Word is broken.");
    }

    [Fact]
    public async Task Run_again_runs_the_same_steps_at_once()
    {
        var result = await ResultAsync(Verdict.Passed, null, StepOutcome.Done, StepOutcome.Done, StepOutcome.Done);

        await result.RunAgainCommand.RunAsync();
        await FlowTests.Until(() => _vera.Session.Plans.Count == 2);

        _vera.Session.Plans[1].Steps.ShouldBe(Plan.Steps);
    }

    [Fact]
    public async Task The_parts_are_saved_with_the_test()
    {
        StepPart[] parts = [new(StepPartKind.Page, PartState.Done, "gmail.com"), new(StepPartKind.Check, PartState.NotSure, "nothing changed")];
        _vera.Session.Run = (plan, _, _) => Task.FromResult(new TestResult(
            Verdict.Inconclusive, true,
            [new TestStep(plan.Steps[0], FakeSession.Done(1, plan.Steps[0]) with { Parts = parts }), new TestStep(plan.Steps[1], null)], null));

        _app.RunTest(_vera.Session, "Insert a rectangle", Plan);
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        var steps = _vera.Past.List().ShouldHaveSingleItem().Steps;
        steps[0].Parts.ShouldBe([new PastPart("Page", "Done", "gmail.com"), new PastPart("Check", "NotSure", "nothing changed")]);
        steps[1].Parts.ShouldBeNull();
    }

    [Fact]
    public async Task A_past_test_shows_its_steps_before_it_runs_again()
    {
        await ResultAsync(Verdict.Passed, null, StepOutcome.Done);
        await _app.PastCommand.RunAsync();

        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();

        _app.Page.ShouldBeOfType<StepsViewModel>().Steps.Count.ShouldBe(3);
        _vera.Session.Plans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_past_test_of_a_closed_app_says_to_open_it()
    {
        await ResultAsync(Verdict.Passed, null, StepOutcome.Done);
        _vera.Running.Clear();
        await _app.PastCommand.RunAsync();
        var apps = (PastTestsViewModel)_app.Page!;

        await apps.Past[0].AgainCommand.RunAsync();

        _app.Page.ShouldBe(apps);
        apps.Notice.ShouldBe("Word isn't open. Open Word first, then choose Run again.");
    }

    [Fact]
    public async Task The_menu_is_away_while_a_test_runs()
    {
        await StartAsync();
        _app.HasMenu.ShouldBeFalse();

        _goOn.SetResult();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        _app.HasMenu.ShouldBeTrue();
    }

    // A test that stays open after `tell`.
    private async Task<RunViewModel> StartAsync(Action<ITestScreen>? tell = null)
    {
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _vera.Session.Run = async (plan, screen, _) =>
        {
            tell?.Invoke(screen);
            told.SetResult();
            await _goOn.Task;
            return FakeSession.Passed(plan);
        };
        _app.RunTest(_vera.Session, "Insert a rectangle", Plan);
        await told.Task;
        return _app.Page.ShouldBeOfType<RunViewModel>();
    }

    private async Task<ResultViewModel> ResultAsync(Verdict verdict, string? problem, params StepOutcome[] outcomes)
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(new TestResult(
            verdict, false, [.. plan.Steps.Select((s, i) => new TestStep(s, i < outcomes.Length ? FakeSession.Done(i + 1, s) with { Outcome = outcomes[i] } : null))], problem));
        _app.RunTest(_vera.Session, "Insert a rectangle", Plan);
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        return (ResultViewModel)_app.Page!;
    }
}
