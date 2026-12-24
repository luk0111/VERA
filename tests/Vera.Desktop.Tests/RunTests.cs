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

        run.Now.ShouldBe("Step 2 of 3");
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

        // Shorter than elsewhere: it has to fit beside "Step 12 of 12".
        _vera.Session.Waiting = "The model's limit per minute is reached, trying again in 7 s";
        run.Activity.ShouldBe("Model limit reached, waiting 7 s");
    }

    [Fact]
    public async Task Only_what_no_part_says_is_in_the_line_above()
    {
        var run = await StartAsync();
        ITestScreen screen = run;
        run.Activity.ShouldBe("Starting…");

        screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, Clicking));
        run.Activity.ShouldBeNull();
        screen.LookingAgain();
        run.Activity.ShouldBe("Looking at the app for the next steps…");
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding, Clicking));
        run.Activity.ShouldBeNull();
        run.Stop();
        run.Activity.ShouldBe("Stopping…");
    }

    [Fact]
    public async Task The_current_step_stays_until_the_next_one_starts()
    {
        var run = await StartAsync();
        ITestScreen screen = run;
        (run.Current, run.ShowsCurrent, run.Now).ShouldBe((null, false, "3 steps"));

        screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, Clicking));
        (run.Current, run.ShowsCurrent, run.Now).ShouldBe((run.Steps[0], true, "Step 1 of 3"));
        screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Parts = Clicked });
        screen.LookingAgain();
        (run.Current, run.ShowsCurrent, run.Now).ShouldBe((run.Steps[0], true, "Step 1 of 3"));

        List<string?> changed = [];
        run.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding, Clicking));
        (run.Current, run.ShowsCurrent, run.Now).ShouldBe((run.Steps[1], true, "Step 2 of 3"));
        changed.ShouldContain(nameof(RunViewModel.Current));

        // The list has the step then; the line above says what it is, as it may be out of sight.
        changed.Clear();
        await run.DetailsCommand.RunAsync();
        (run.Current, run.ShowsCurrent, run.Now).ShouldBe((run.Steps[1], false, "Step 2 of 3: click Delete"));
        changed.ShouldContain(nameof(RunViewModel.ShowsCurrent));
        changed.ShouldContain(nameof(RunViewModel.Now));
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

        run.Now.ShouldBe("Step 4 of 4");
        run.Current!.Text.ShouldBe("click Shapes");
    }

    // The steps after the one that couldn't be done never run: the new ones take their place.
    [Fact]
    public async Task Another_way_takes_the_place_of_the_steps_left()
    {
        var run = await StartAsync(screen =>
        {
            screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Outcome = StepOutcome.NotDone, Message = "I can't find it" });
            screen.LookingAgain();
            screen.AnotherWay(1);
            screen.MoreSteps(FakeSession.Steps("press f3", "expect the rectangle"));
            screen.Activity(new StepActivity(2, Plan.Steps[0], StepPhase.Acting));
        });

        run.Steps.Select(s => (s.Number, s.Text, s.State)).ShouldBe([
            (1, "click Insert", StepState.Unfinished), (2, "press f3", StepState.Running), (3, "expect the rectangle", StepState.Waiting)]);
        _app.Talk.Lines.ShouldContain(l => l.ByVera && l.Text == "Step 1 couldn't be done, so I try another way.");
    }

    [Fact]
    public async Task A_result_after_another_way_shows_the_step_that_couldnt_be_done()
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(new TestResult(Verdict.Passed, false, [
            new TestStep(plan.Steps[0], FakeSession.Done(1, plan.Steps[0]) with { Outcome = StepOutcome.NotDone, Message = "I can't find it" }) { Replaced = true },
            new TestStep(plan.Steps[1], FakeSession.Done(2, plan.Steps[1]) with { Detour = "Step 1 couldn't be done, so VERA tried another way." })], null));

        _app.RunTest(_vera.Session, "Insert a rectangle", Plan);
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        var result = (ResultViewModel)_app.Page!;
        (result.Ending, result.Selected!.Number, result.Selected.State).ShouldBe((Ending.Passed, 1, StepState.Unfinished));
        result.WorthALook.ShouldBe("Worth a look: step 2 didn't go as planned.");
        _vera.Past.List().ShouldHaveSingleItem().Commands().ShouldHaveSingleItem().ToString().ShouldBe(Plan.Steps[1].ToString());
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

        // Until it is saved, its file is still in use.
        await FlowTests.Until(() => _app.Page is ResultViewModel next && next != result);

        _vera.Session.Plans.Count.ShouldBe(2);
        _vera.Session.Plans[1].Steps.ShouldBe(Plan.Steps);
        _vera.Past.List().Count.ShouldBe(2);
    }

    // VERA's own steps never do what it must not, also when the test runs again: one of them is enough.
    [Theory]
    [InlineData("the tester's own", false, "click Insert", "expect the rectangle")]
    [InlineData("stopped before another way", false, "click Insert")]
    [InlineData("looked again", true, "click Insert", "expect the rectangle", "click Delete")]
    [InlineData("another way", true, "click Insert", "click Delete")]
    public async Task Steps_VERA_wrote_on_the_way_stay_its_own(string how, bool proposed, params string[] ran)
    {
        _vera.Session.Run = (_, _, _) => Task.FromResult(new TestResult(Verdict.Passed, false,
            [.. FakeSession.Steps(ran).Select((s, i) => new TestStep(s, FakeSession.Done(i + 1, s)) { Replaced = how.Contains("way", StringComparison.Ordinal) && i == 0 })], null));

        // Changed by the tester before the run.
        _app.RunTest(_vera.Session, "Insert a rectangle", new TestPlan(FakeSession.Steps("click Insert", "expect the rectangle"), LookAgain: false, ProposedByVera: false));
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        _vera.Past.List().ShouldHaveSingleItem().ProposedByVera.ShouldBe(proposed);
        var result = (ResultViewModel)_app.Page!;
        result.Snapshot().ProposedByVera.ShouldBe(proposed);
        if (how == "stopped before another way")
        {
            // Nothing is left to run.
            return;
        }

        await result.RunAgainCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel next && next != result);
        _vera.Session.Plans[1].ProposedByVera.ShouldBe(proposed);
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
    public async Task The_running_step_is_open_and_the_last_one_closes()
    {
        var run = await StartAsync(screen =>
        {
            screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, Clicking));
            screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Parts = Clicked });
            screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding, Clicking));
        });

        run.Steps.Select(s => s.IsOpen).ShouldBe([false, true, false]);
        run.Steps.Select(s => s.ShowsMarks).ShouldBe([true, false, false]);
        run.Steps[2].HasParts.ShouldBeFalse();
        run.Steps[1].Parts.Select(p => p.Text).ShouldBe(["Document1", "Looking for it…", "Not done yet", "Did it work?"]);
        run.Steps[1].Parts.Select(p => p.Spoken).ShouldBe(
            ["Page, done: Document1", "Find, running: Looking for it…", "Do, waiting: Not done yet", "Check, waiting: Did it work?"]);
        run.Steps[0].Parts.Select(p => p.Spoken).ShouldBe(
            ["Page, done: Document1", "Find, done: tab \"Insert\"", "Do, done: Clicked", "Check, not sure: Nothing changed on the screen"]);
    }

    [Fact]
    public async Task A_step_the_tester_opened_stays_open()
    {
        var run = await StartAsync(screen =>
        {
            screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Parts = Clicked });
            screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding, Clicking));
        });
        ITestScreen screen = run;

        run.Steps[0].Spoken.ShouldBe("1. click Insert, done, closed");
        await run.Steps[0].ToggleCommand.RunAsync();
        run.Steps[0].Spoken.ShouldBe("1. click Insert, done, open");
        screen.Finished(FakeSession.Done(2, Plan.Steps[1]) with { Parts = Clicked });
        screen.Activity(new StepActivity(3, Plan.Steps[2], StepPhase.Finding, Clicking));
        await run.Steps[2].ToggleCommand.RunAsync();
        screen.Activity(new StepActivity(3, Plan.Steps[2], StepPhase.Acting, Clicked));

        run.Steps.Select(s => s.IsOpen).ShouldBe([true, false, false]);
    }

    [Theory]
    [InlineData(StepOutcome.CheckFailed)]
    [InlineData(StepOutcome.NotDone)]
    public async Task A_step_that_went_wrong_stays_open(StepOutcome outcome)
    {
        var run = await StartAsync(screen =>
        {
            screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, Clicking));
            screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with
            {
                Outcome = outcome,
                Parts = [Clicking[0], new StepPart(StepPartKind.Find, PartState.Failed, "nothing fits"), .. Clicking[2..]],
            });
        });

        run.Steps[0].IsOpen.ShouldBeTrue();
        run.Steps[0].Parts.Select(p => p.Spoken).ShouldBe(["Page, done: Document1", "Find, failed: Nothing fits", "Do: Not run", "Check: Not run"]);
    }

    [Fact]
    public async Task A_message_isnt_said_twice()
    {
        var run = await StartAsync(screen =>
        {
            screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Message = "clicked tab \"Insert\" (element 7)", Parts = Clicked });
            screen.Finished(FakeSession.Done(2, Plan.Steps[1]) with
            {
                Outcome = StepOutcome.NotDone, Message = "nothing fits.", Parts = [Clicking[0], new StepPart(StepPartKind.Find, PartState.Failed, "nothing fits")],
            });
        });

        run.Steps.Select(s => s.Said).ShouldBe([null, null, null]);
        await run.Steps[0].ToggleCommand.RunAsync();
        run.Steps[0].IsOpen.ShouldBeTrue();
        run.Steps[0].Said.ShouldBeNull();
    }

    [Theory]
    [InlineData("Find", "nothing fits", "Nothing fits. Step 3 didn't seem to change anything.", "Step 3 didn't seem to change anything.")]
    [InlineData("Find", "Two fit. Which one?", "two fit. Which one? VERA is on google.com, not on wikipedia.org.", "VERA is on google.com, not on wikipedia.org.")]
    [InlineData("Do", "The window is gone", "The button is off. The window is gone. Open it again!", "The button is off. Open it again!")]
    [InlineData("Do", "The window is gone", "It has no name", "It has no name")]
    public void What_no_part_says_is_still_read(string kind, string part, string message, string said) =>
        Past(new PastStep("click Insert", "NotDone", message, null, [new PastPart("Page", "Done", "Document1"), new PastPart(kind, "Failed", part)]))
            .Steps[0].Said.ShouldBe(said);

    [Fact]
    public void Only_an_action_leaves_a_failed_check_to_its_part()
    {
        const string Message = "VERA couldn't get to wikipedia.org. It is still on google.com.";
        PastPart[] check = [new("Check", "Failed", "Still on google.com, not on wikipedia.org")];
        var result = Past(
            new PastStep("press enter", "NotDone", Message, null, [new PastPart("Do", "Done", "pressed enter"), .. check]),
            new PastStep("expect the article", "NotDone", Message, null, [new PastPart("Find", "Done", "text \"Cat\""), .. check]),
            new PastStep("expect the rectangle", "CheckFailed", "The rectangle isn't there. The page shows a circle.", null, [new PastPart("Check", "Failed", "The rectangle isn't there")]));

        result.Steps.Select(s => s.Said).ShouldBe([null, Message, "The page shows a circle."]);
    }

    [Fact]
    public void A_step_says_aloud_how_it_went()
    {
        var parts = Saved(Clicked);
        var result = Past(
            new PastStep("click Insert", "Done", "clicked", null, parts),
            new PastStep("click Delete", "NotDone", "nothing fits", null, parts),
            new PastStep("expect the rectangle", "CheckFailed", "It isn't there", null, parts),
            new PastStep("click Save", "Done", "clicked", null),
            new PastStep("click Close", null, null, null));

        result.Steps.Select(s => s.Spoken).ShouldBe([
            "1. click Insert, done, closed", "2. click Delete, couldn't be done, open", "3. expect the rectangle, problem, open", "4. click Save, done", "5. click Close, not run",
        ]);
    }

    [Fact]
    public void The_tip_says_what_a_click_does()
    {
        var result = Past(
            new PastStep("click Insert", "NotDone", "nothing fits", null, Saved(Clicked)),
            new PastStep("click Delete", "Done", "clicked", null, Saved(Clicked)));
        var step = result.Steps[0];
        step.ToggleTip.ShouldBe("Hide what VERA did");
        result.Steps[1].ToggleTip.ShouldBe("Show what VERA did");

        // Open but not picked: a click only picks it, for its picture.
        result.Selected = result.Steps[1];
        step.ToggleTip.ShouldBe("Show what VERA saw");
        step.ToggleCommand.Execute();
        (step.IsOpen, result.Selected).ShouldBe((true, step));
        step.ToggleTip.ShouldBe("Hide what VERA did");
        step.ToggleCommand.Execute();
        step.IsOpen.ShouldBeFalse();
        step.ToggleTip.ShouldBe("Show what VERA did");
    }

    [Fact]
    public async Task A_report_changes_only_the_part_that_changed()
    {
        var run = await StartAsync(screen => screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, Clicking)));
        var step = run.Steps[0];
        var lines = step.Parts;
        List<string?> changed = [];
        step.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        foreach (var line in lines)
        {
            line.PropertyChanged += (_, e) => changed.Add($"{line.Label}.{e.PropertyName}");
        }

        ((ITestScreen)run).Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, [Clicking[0], Clicked[1], .. Clicking[2..]]));

        step.Parts.ShouldBeSameAs(lines);
        changed.Where(c => c != nameof(StepLine.Said)).ShouldBe(["Find.State", "Find.Text", "Find.Spoken"]);
    }

    [Fact]
    public async Task A_note_is_said_with_its_part()
    {
        var run = await StartAsync(screen => screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, Clicking)));
        var line = run.Steps[0].Parts[1];
        line.Note.ShouldBeNull();
        List<string?> changed = [];
        line.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        ((ITestScreen)run).Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Finding, [Clicking[0], Clicked[1] with { Note = "Not the menu" }, .. Clicking[2..]]));

        (line.Note, line.Spoken).ShouldBe(("Not the menu", "Find, done: tab \"Insert\". Not the menu"));
        changed.ShouldBe(["State", "Text", "Note", "Spoken"], ignoreOrder: true);
    }

    // The model's own words, which can repeat text from the screen: the tester sees them in the result, and no file has them.
    [Fact]
    public async Task A_note_is_in_the_result_but_isnt_saved()
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(new TestResult(
            Verdict.Passed, true, [new TestStep(plan.Steps[0], FakeSession.Done(1, plan.Steps[0]) with { Parts = [Clicked[0], Clicked[1] with { Note = "Not the menu" }, .. Clicked[2..]] })], null));

        _app.RunTest(_vera.Session, "Insert a rectangle", Plan);
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        ((ResultViewModel)_app.Page!).Steps[0].Parts[1].Note.ShouldBe("Not the menu");
        _vera.Past.List().ShouldHaveSingleItem().Steps[0].Parts![1].ShouldBe(new PastPart("Find", "Done", "tab \"Insert\""));
    }

    // The step is done and the test passed: only this says that it went another way.
    [Fact]
    public async Task A_second_try_is_said_while_it_runs_in_the_result_and_later()
    {
        var goOn = new TaskCompletionSource();
        _vera.Session.Run = async (plan, screen, _) =>
        {
            var first = FakeSession.Done(1, plan.Steps[0]) with { Parts = Clicked, Detour = Detour };
            screen.Finished(first);
            await goOn.Task;
            return new TestResult(Verdict.Passed, false, [new TestStep(plan.Steps[0], first), new TestStep(plan.Steps[1], FakeSession.Done(2, plan.Steps[1]))], null);
        };

        _app.RunTest(_vera.Session, "Insert a rectangle", Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();
        await FlowTests.Until(() => run.Steps[0].State == StepState.Done);
        (run.Steps[0].Said, run.Steps[0].Detour).ShouldBe((null, Detour));

        goOn.SetResult();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        Says((ResultViewModel)_app.Page!);
        _app.Talk.Lines[^1].Text.ShouldEndWith("Worth a look: step 1 didn't go as planned.");
        Says(new ResultViewModel(_app, _vera.Past.List().ShouldHaveSingleItem(), null));

        static void Says(ResultViewModel result)
        {
            (result.Ending, result.Headline).ShouldBe((Ending.Passed, "Passed"));
            result.WorthALook.ShouldBe("Worth a look: step 1 didn't go as planned.");
            result.Steps.Select(s => s.Detour).ShouldBe([Detour, null]);
        }
    }

    private const string Detour = "Typing into field \"Search\" did nothing, so VERA used field \"Filter\".";

    [Theory]
    [InlineData("Passed", "", null)]
    [InlineData("Passed", "2", "Worth a look: step 2 didn't go as planned.")]
    [InlineData("Passed", "2 5", "Worth a look: steps 2 and 5 didn't go as planned.")]
    [InlineData("Passed", "1 2 5", "Worth a look: steps 1, 2 and 5 didn't go as planned.")]
    [InlineData("Failed", "2", null)] // Something else is worth a look first.
    public void A_passed_test_names_the_steps_that_went_another_way(string verdict, string steps, string? says)
    {
        var other = steps.Split(' ');
        var test = new PastTest("Test", "Word", DateTimeOffset.Now, verdict,
            [.. Enumerable.Range(1, 5).Select(i => new PastStep("click Insert", "Done", "clicked", null) { Detour = other.Contains($"{i}") ? Detour : null })], true);

        new ResultViewModel(_app, test, null).WorthALook.ShouldBe(says);
    }

    [Fact]
    public void In_a_result_the_picked_step_is_open()
    {
        var result = Past(
            new PastStep("click Insert", "Done", "clicked", null, Saved(Clicked)),
            new PastStep("click Delete", "Done", "clicked", null, Saved(Clicked)),
            new PastStep("expect the rectangle", "CheckFailed", "It isn't there", null, [new PastPart("Check", "Failed", "It isn't there")]));
        result.Steps.Select(s => s.IsOpen).ShouldBe([false, false, true]);

        result.Selected = result.Steps[0];
        result.Steps.Select(s => s.IsOpen).ShouldBe([true, false, true]);

        // As with a click on it.
        result.Steps[1].ToggleCommand.Execute();
        result.Selected.ShouldBe(result.Steps[1]);
        result.Steps.Select(s => s.IsOpen).ShouldBe([false, true, true]);

        result.Steps[1].ToggleCommand.Execute();
        result.Steps[1].IsOpen.ShouldBeFalse();
        result.Steps[1].ToggleCommand.Execute();
        result.Steps[2].ToggleCommand.Execute();
        result.Steps[2].ToggleCommand.Execute();
        result.Steps[0].ToggleCommand.Execute();

        // The one that went wrong was closed by the tester.
        result.Steps.Select(s => s.IsOpen).ShouldBe([true, false, false]);
    }

    [Fact]
    public void What_an_older_or_newer_version_saved_still_shows()
    {
        var result = Past(
            new PastStep("click Insert", "Done", "clicked", null),
            new PastStep("click Delete", "Done", "clicked", null, [
                new PastPart("Page", "Done", "Document1"), new PastPart("Guess", "Done", "?"), new PastPart("Do", "Skipped", "?"), new PastPart("7", "Done", "?"), new PastPart("Check", "Running", "Checking…"),
            ]));

        var old = result.Steps[0];
        (old.HasParts, old.IsOpen, old.ShowsMarks, old.Said).ShouldBe((false, false, false, "clicked"));
        result.Steps[1].Parts.Select(p => p.Spoken).ShouldBe(["Page, done: Document1", "Check, not sure: Checking…"]);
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

    private static readonly StepPart[] Clicking =
    [
        new(StepPartKind.Page, PartState.Done, "Document1"), new(StepPartKind.Find, PartState.Running, "Looking for it…"),
        new(StepPartKind.Do, PartState.Waiting, ""), new(StepPartKind.Check, PartState.Waiting, ""),
    ];

    private static readonly StepPart[] Clicked =
    [
        new(StepPartKind.Page, PartState.Done, "Document1"), new(StepPartKind.Find, PartState.Done, "tab \"Insert\""),
        new(StepPartKind.Do, PartState.Done, "clicked"), new(StepPartKind.Check, PartState.NotSure, "Nothing changed on the screen"),
    ];

    private static List<PastPart> Saved(IEnumerable<StepPart> parts) => [.. parts.Select(p => new PastPart(p.Kind.ToString(), p.State.ToString(), p.Text))];

    private ResultViewModel Past(params PastStep[] steps) =>
        new(_app, new PastTest("Insert a rectangle", "Word", DateTimeOffset.Now, "Failed", steps, ProposedByVera: true), session: null);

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
