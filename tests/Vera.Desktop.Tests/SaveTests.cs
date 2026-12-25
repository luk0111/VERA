using Vera.Application;
using Vera.Core;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>Save, on the page where a test is written, on its steps and on its result.</summary>
public sealed class SaveTests : IDisposable
{
    private const string SavedAsRectangle = "Saved as “Rectangle”. You find it under Saved tests.";

    private static readonly DateTimeOffset Earlier = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public SaveTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task Text_is_saved_with_a_name_and_then_over_it()
    {
        var write = await WritingAsync("Insert a rectangle\nand check it");
        var saving = write.SaveCommand.RunAsync();
        _app.Question!.Name.ShouldBe("Insert a rectangle");
        (_app.Question.Text, _app.Question.Yes, _app.Question.No).ShouldBe(("Name this test", "Save", "Cancel"));
        _app.Question.Name = " Rectangle ";
        _app.Question.Close(Reply.Yes);
        await saving;
        write.SavedNote.ShouldBe(SavedAsRectangle);
        write.Text += " again";
        write.SavedNote.ShouldBeNull();
        await write.SaveCommand.RunAsync();
        _app.HasQuestion.ShouldBeFalse();
        write.SavedNote.ShouldBe("Saved.");
        var saved = _vera.Saved.List().Single();
        saved.What.ShouldBe("Insert a rectangle\nand check it again");
        (saved.Name, saved.App, saved.IsDraft).ShouldBe(("Rectangle", "Word", false));
        saved.When.ShouldBeGreaterThan(DateTimeOffset.Now.AddMinutes(-1));
    }

    [Fact]
    public async Task With_nothing_written_there_is_nothing_to_save()
    {
        var write = await WritingAsync("");
        var told = 0;
        write.SaveCommand.CanExecuteChanged += (_, _) => told++;

        write.SaveCommand.CanExecute().ShouldBeFalse();
        write.Snapshot().ShouldBeNull();
        write.Text = "  ";
        write.SaveCommand.CanExecute().ShouldBeFalse();
        (told, write.Text) = (0, "x");

        write.SaveCommand.CanExecute().ShouldBeTrue();
        told.ShouldBe(1);
    }

    // What the tester wrote before VERA's question is part of the test, also when the box is empty.
    [Fact]
    public async Task An_answered_question_is_saved_with_the_test()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") });
        var write = await WritingAsync("Insert a rectangle");
        await write.MakeStepsCommand.RunAsync();
        write.Text = "";

        write.SaveCommand.CanExecute().ShouldBeTrue();
        await SaveAsync(write, starts: "Insert a rectangle");

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.What, saved.Asked.ShouldHaveSingleItem()).ShouldBe(("", "Insert a rectangle"));
        saved.Talk!.Select(l => (l.ByVera, l.Text)).ShouldBe([(false, "Insert a rectangle"), (true, "Which document?")]);
    }

    [Fact]
    public async Task While_VERA_writes_the_steps_nothing_is_saved()
    {
        var writing = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => writing.Task;
        var write = await WritingAsync("Insert a rectangle");
        await SaveAsync(write);

        var making = write.MakeStepsCommand.RunAsync();
        write.SaveCommand.CanExecute().ShouldBeFalse();
        writing.SetResult(new StepProposal("Which document?", []));
        await making;

        write.SaveCommand.CanExecute().ShouldBeTrue();

        // What VERA answered isn't in the file.
        write.SavedNote.ShouldBeNull();
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Steps_are_saved_as_they_are_written(bool changed)
    {
        ProposeWithSheet();
        var steps = await StepsAsync();
        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        if (changed)
        {
            steps.Steps[0].Text = "click File";
            steps.Steps[1].Text = "dance wildly";
            await steps.AddCommand.RunAsync();
        }

        await SaveAsync(steps, starts: "Insert a rectangle");

        steps.SavedNote.ShouldBe(SavedAsRectangle);
        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        saved.Steps.ShouldBe(changed ? ["click File", "dance wildly", ""] : ["click Insert", "expect the rectangle"]);
        (saved.What, saved.App, saved.ProposedByVera, saved.LookAgain).ShouldBe(("Insert a rectangle", "Word", !changed, false));
        saved.Note.ShouldBe(changed ? null : "First the way there.");
        saved.LeftOut.ShouldBe(["It is red"]);
        saved.Sheet!.PassesWhen.ShouldHaveSingleItem().Text.ShouldBe("A rectangle is shown");
        saved.Talk!.Select(l => l.Text).ShouldBe(_app.Talk.Lines.Select(l => l.Text));
        steps.Steps[0].Error.ShouldBeNull();
        _vera.Session.Plans.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("a step is written")]
    [InlineData("a step is deleted")]
    [InlineData("a step is added")]
    [InlineData("a condition is left out")]
    public async Task The_note_goes_with_the_next_change_of_the_steps(string change)
    {
        var sheet = new TaskSheet("A rectangle is inserted", null, [new PassCondition("It is red", [])], []);
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle")) { Sheet = sheet });
        var steps = await StepsAsync();
        await SaveAsync(steps);
        steps.SavedNote.ShouldNotBeNull();
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();

        await (change switch
        {
            "a step is deleted" => steps.Steps[0].DeleteCommand,
            "a step is added" => steps.AddCommand,
            "a condition is left out" => steps.Understood!.Conditions[0].LeaveOutCommand,
            _ => new Command(() => steps.Steps[0].Text = "click File"),
        }).RunAsync();

        steps.SavedNote.ShouldBeNull();
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeTrue();
        await steps.SaveCommand.RunAsync();
        steps.SavedNote.ShouldBe("Saved.");
        _vera.Saved.List().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Cancel_saves_nothing()
    {
        var write = await WritingAsync("Insert a rectangle");

        var saving = write.SaveCommand.RunAsync();
        _app.Question!.Close(Reply.No);
        await saving;

        (write.SavedNote, write.SaveProblem).ShouldBe((null, null));
        _vera.Saved.List().ShouldBeEmpty();
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
    }

    [Fact]
    public async Task When_it_cant_be_saved_the_page_says_so()
    {
        // A file stands where the folder should be.
        var folder = Path.Combine(_vera.FolderPath, "saved");
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(folder, "", TestContext.Current.CancellationToken);
        var write = await WritingAsync("Insert a rectangle");

        await SaveAsync(write);

        _app.Page.ShouldBe(write);
        write.SaveProblem.ShouldNotBeNull().ShouldStartWith("VERA couldn't save the test: ");
        write.SaveProblem!.Length.ShouldBeGreaterThan("VERA couldn't save the test: ".Length);
        write.SavedNote.ShouldBeNull();
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();

        write.Text += ".";
        write.SaveProblem.ShouldBeNull();
        File.Delete(folder);
        await SaveAsync(write);
        (write.SavedNote, write.SaveProblem).ShouldBe((SavedAsRectangle, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_result_is_saved_and_its_run_knows_it(bool fromThePast)
    {
        await RunAsync(await StepsAsync());
        if (fromThePast)
        {
            await _app.PastCommand.RunAsync();
            await ((PastTestsViewModel)_app.Page!).Past[0].OpenCommand.RunAsync();
        }

        var result = (ResultViewModel)_app.Page!;
        await SaveAsync(result, starts: "Insert a rectangle");

        result.SavedNote.ShouldBe(SavedAsRectangle);
        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.What, saved.App, saved.ProposedByVera, saved.LookAgain).ShouldBe(("Insert a rectangle", "Word", true, false));
        saved.Steps.ShouldBe(["click Insert", "expect the rectangle"]);
        saved.Talk!.Count.ShouldBe(result.Talk.Count);
        var run = _vera.Past.List().ShouldHaveSingleItem();
        (run.SavedId, run.Title).ShouldBe((saved.Id, "Rectangle"));

        await result.SaveCommand.RunAsync();
        result.SavedNote.ShouldBe("Saved.");
        _vera.Saved.List().ShouldHaveSingleItem();

        // Only the test that just ran is the one being made.
        _app.Keeper.SavedId.ShouldBe(fromThePast ? null : saved.Id);
    }

    [Fact]
    public async Task A_result_is_saved_without_the_steps_another_way_replaced()
    {
        var test = new PastTest("Insert a rectangle", "Word", Earlier, "Inconclusive",
            [new("click Insert", "Done", null, null), new("click Shapes", "NotDone", null, null) { Replaced = true }, new("click Forms", "Done", null, null)], true, Unfinished: true);
        var result = new ResultViewModel(_app, _vera.Past.Save(test), session: null);

        await SaveAsync(result);

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        saved.Steps.ShouldBe(["click Insert", "click Forms"]);
        (saved.LookAgain, saved.Talk).ShouldBe((true, null));
    }

    // Deleted by the tester or by another window meanwhile.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_result_whose_saved_test_is_gone_is_a_new_one(bool fromThePast)
    {
        var id = await RanSavedAsync();
        _vera.Saved.Delete(id);
        var result = fromThePast ? new ResultViewModel(_app, _vera.Past.List()[0], session: null) : (ResultViewModel)_app.Page!;

        await SaveAsync(result, starts: "Insert a rectangle");

        result.SavedNote.ShouldBe(SavedAsRectangle);
        _vera.Saved.List().ShouldHaveSingleItem().Id.ShouldBe(_vera.Past.List()[0].SavedId);
    }

    // The steps were changed and saved after that run: they are the ones the tester wants.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_old_result_never_goes_over_newer_steps(bool fromThePast)
    {
        var id = await RanSavedAsync();
        var result = (ResultViewModel)_app.Page!;
        if (fromThePast)
        {
            await result.ChangeStepsCommand.RunAsync();
            var steps = (StepsViewModel)_app.Page!;
            steps.Steps[0].Text = "click File";
            await SaveOverAsync(steps);
            result = await OpenPastAsync();
        }
        else
        {
            // While the result is open.
            ChangeSaved(id);
        }

        var saving = result.SaveCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Name.ShouldBe("Rectangle");
        _app.Question.Close(Reply.No);
        await saving;
        (result.SavedNote, result.SaveProblem).ShouldBe((null, null));
        _vera.Saved.List().ShouldHaveSingleItem().Steps[0].ShouldBe("click File");
        _vera.Past.List().ShouldHaveSingleItem().SavedId.ShouldBe(id);

        await SaveAsync(result, starts: "Rectangle", name: "Old rectangle");

        result.SavedNote.ShouldBe("Saved as “Old rectangle”. You find it under Saved tests.");
        var added = _vera.Saved.List().Single(t => t.Id != id);
        (added.Name, added.Steps[0]).ShouldBe(("Old rectangle", "click Insert"));
        (_vera.Saved.Find(id)!.Name, _vera.Saved.Find(id)!.Steps[0]).ShouldBe(("Rectangle", "click File"));
        var run = _vera.Past.List().ShouldHaveSingleItem();
        (run.SavedId, run.Title).ShouldBe((added.Id, "Old rectangle"));
        _app.Keeper.SavedId.ShouldBe(fromThePast ? id : added.Id);

        await SaveOverAsync(result);
        (result.SavedNote, _vera.Saved.List().Count).ShouldBe(("Saved.", 2));
    }

    [Fact]
    public async Task An_old_result_with_the_same_steps_is_saved_already()
    {
        ProposeWithSheet();
        var steps = await StepsAsync();
        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        await SaveAsync(steps);
        await RunAsync(steps);
        var first = (ResultViewModel)_app.Page!;
        await FlowTests.RunToEndAsync(_app, first.RunAgainCommand.RunAsync);
        await SaveOverAsync((ResultViewModel)_app.Page!);
        var newer = _vera.Saved.List().ShouldHaveSingleItem();

        var old = await OpenPastAsync(1);
        await SaveOverAsync(old);

        old.SavedNote.ShouldBe("Saved.");
        var kept = _vera.Saved.List().ShouldHaveSingleItem();
        (kept.Id, kept.Name, kept.Note).ShouldBe((newer.Id, "Rectangle", "First the way there."));
        kept.LeftOut.ShouldBe(["It is red"]);

        // What was said in the second run stays.
        kept.Talk!.Count.ShouldBe(newer.Talk!.Count);
        kept.Talk.Count.ShouldBeGreaterThan(old.Talk.Count);
    }

    [Fact]
    public async Task A_draft_goes_also_when_the_result_was_saved_already()
    {
        await RanSavedAsync();
        var result = (ResultViewModel)_app.Page!;
        await SaveOverAsync(result);
        _app.Keeper.KeepDraft(result.Snapshot() with { Steps = ["click File"] });
        _vera.Saved.List().Count.ShouldBe(2);

        await SaveOverAsync(result);

        result.SavedNote.ShouldBe("Saved.");
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeFalse();
        _app.Keeper.IsUnsaved(result.Snapshot()).ShouldBeFalse();
    }

    // The rules for VERA's own steps end where the tester changed them, and only there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_saved_result_says_whose_the_steps_are(bool changed)
    {
        var steps = await StepsAsync();
        if (changed)
        {
            steps.Steps[0].Text = "click File";
        }

        await RunAsync(steps);
        await SaveAsync((ResultViewModel)_app.Page!);

        _vera.Saved.List().ShouldHaveSingleItem().ProposedByVera.ShouldBe(!changed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Steps_of_a_past_test_stay_whose_they_are(bool proposed)
    {
        _vera.Past.Save(new PastTest("Insert a rectangle", "Word", Earlier, "Passed", [new PastStep("click Insert", "Done", null, null)], proposed));
        _app.PickApp();
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();

        await SaveAsync((StepsViewModel)_app.Page!);

        _vera.Saved.List().ShouldHaveSingleItem().ProposedByVera.ShouldBe(proposed);
    }

    [Fact]
    public async Task A_result_is_saved_with_what_was_understood_and_the_note()
    {
        ProposeWithSheet();
        await RunAsync(await StepsAsync());

        await SaveAsync((ResultViewModel)_app.Page!);

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        saved.Note.ShouldBe("First the way there.");
        saved.Sheet!.PassesWhen.Select(c => c.Text).ShouldBe(["A rectangle is shown", "It is red"]);
    }

    // The past tests don't know them, and the saved test still does.
    [Fact]
    public async Task What_was_left_out_stays_when_the_result_is_saved()
    {
        ProposeWithSheet();
        var steps = await StepsAsync();
        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        await SaveAsync(steps);
        await RunAsync(steps);

        await SaveOverAsync((ResultViewModel)_app.Page!);

        _vera.Saved.List().ShouldHaveSingleItem().LeftOut.ShouldBe(["It is red"]);
    }

    // A virus scanner holds the file for a moment: the test isn't gone, and a second file would be one too many.
    [Theory]
    [InlineData("the steps")]
    [InlineData("the past result")]
    [InlineData("the past result's steps")]
    public async Task A_saved_test_that_cant_be_read_for_a_moment_isnt_a_new_one(string page)
    {
        var id = await RanSavedAsync();
        if (page == "the steps")
        {
            await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();
        }
        else
        {
            await OpenPastAsync();
        }

        using (Lock(id))
        {
            if (page == "the past result's steps")
            {
                await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();
            }

            // Windows doesn't let anyone write it now either, and then the page says so.
            await SaveOverAsync((ISavablePage)_app.Page!);
        }

        await SaveOverAsync((ISavablePage)_app.Page!);

        ((SavablePage)_app.Page!).SavedNote.ShouldBe("Saved.");
        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.Id, saved.Name).ShouldBe((id, "Rectangle"));
    }

    // Nobody knows if its steps are newer.
    [Fact]
    public async Task A_result_never_goes_over_a_saved_test_that_cant_be_read()
    {
        var id = await RanSavedAsync();
        var result = (ResultViewModel)_app.Page!;

        using (Lock(id))
        {
            await SaveOverAsync(result);
        }

        result.SavedNote.ShouldBeNull();
        result.SaveProblem.ShouldBe("VERA couldn't save the test: The saved test can't be read right now. Try again in a moment.");
    }

    [Fact]
    public async Task A_result_can_be_saved_when_its_run_is_gone()
    {
        await RunAsync(await StepsAsync());
        _vera.Past.Delete(_vera.Past.List()[0]);
        var result = (ResultViewModel)_app.Page!;

        await SaveAsync(result);

        (result.SavedNote, result.SaveProblem).ShouldBe((SavedAsRectangle, null));
        _vera.Past.List().ShouldBeEmpty();
    }

    [Fact]
    public async Task Running_a_saved_test_says_which_one()
    {
        var id = await RanSavedAsync();

        (_vera.Past.List()[0].SavedId, _vera.Past.List()[0].Title).ShouldBe((id, "Rectangle"));

        // Another test is another one.
        await RunAsync(await StepsAsync());
        _vera.Past.List().Count(t => t.SavedId is null && t.Title is null).ShouldBe(1);
    }

    // A test that ran is in the past tests, so there is something to save only once it changes. Save then writes over the test it came from.
    [Theory]
    [InlineData("the result")]
    [InlineData("the past result")]
    [InlineData("the past tests")]
    public async Task A_test_that_ran_goes_on_as_the_saved_one(string from)
    {
        var id = await RanSavedAsync();
        if (from != "the result")
        {
            // Another test was made meanwhile.
            await WritingAsync("something else");
            await _app.PastCommand.RunAsync();
        }

        if (from == "the past result")
        {
            await ((PastTestsViewModel)_app.Page!).Past[0].OpenCommand.RunAsync();
        }

        var opening = (_app.Page switch
        {
            PastTestsViewModel past => past.Past[0].AgainCommand,
            var result => ((ResultViewModel)result!).ChangeStepsCommand,
        }).RunAsync();
        _app.Question?.Close(Reply.No); // The other test isn't saved.
        await opening;

        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();
        steps.Steps[0].Text = "click File";
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeTrue();
        steps.Steps[0].Text = "click Insert";
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();

        steps.Steps[0].Text = "click File";
        await steps.SaveCommand.RunAsync();
        steps.SavedNote.ShouldBe("Saved.");
        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.Id, saved.Name, saved.Steps[0]).ShouldBe((id, "Rectangle", "click File"));
    }

    // The steps it ran with aren't the ones the tester kept since: they are another test, and nothing is lost by saving them.
    [Theory]
    [InlineData("Run again in the past tests")]
    [InlineData("Run again on the past result")]
    [InlineData("Change the steps on the past result")]
    [InlineData("Change the steps on the result")]
    public async Task An_old_run_goes_on_as_a_new_test_when_its_saved_test_changed(string from)
    {
        var id = await RanSavedAsync();
        ChangeSaved(id);
        if (from != "Change the steps on the result")
        {
            await OpenPastAsync();
        }

        if (from == "Run again in the past tests")
        {
            await _app.PastCommand.RunAsync();
        }

        await (_app.Page switch
        {
            PastTestsViewModel past => past.Past[0].AgainCommand,
            ResultViewModel result when from.StartsWith("Run again", StringComparison.Ordinal) => result.RunAgainCommand,
            var result => ((ResultViewModel)result!).ChangeStepsCommand,
        }).RunAsync();

        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        steps.Steps[0].Text.ShouldBe("click Insert");
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();
        await RunAsync(steps);
        var again = _vera.Past.List()[0];
        (again.SavedId, again.Title).ShouldBe((null, null));

        await SaveAsync((ISavablePage)_app.Page!, starts: "Rectangle", name: "Old rectangle");
        _vera.Saved.List().Select(t => (t.Name, t.Steps[0])).ShouldBe([("Rectangle", "click File"), ("Old rectangle", "click Insert")], ignoreOrder: true);
    }

    // It doesn't open its steps first, so it has to notice by itself.
    [Fact]
    public async Task A_result_that_runs_again_never_goes_over_newer_steps()
    {
        var id = await RanSavedAsync();
        ChangeSaved(id);
        var first = (ResultViewModel)_app.Page!;

        await FlowTests.RunToEndAsync(_app, first.RunAgainCommand.RunAsync);

        await SaveAsync((ISavablePage)_app.Page!, starts: "Rectangle", name: "Old rectangle");
        _vera.Saved.Find(id)!.Steps[0].ShouldBe("click File");
    }

    // What was planned after the step VERA replaced is only in the saved test.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_result_with_another_way_never_goes_over_its_saved_test(bool fromThePast)
    {
        var id = await RanAnotherWayAsync();
        var result = fromThePast ? await OpenPastAsync() : (ResultViewModel)_app.Page!;

        await SaveAsync(result, starts: "Rectangle", name: "Rectangle by Forms");

        result.SavedNote.ShouldBe("Saved as “Rectangle by Forms”. You find it under Saved tests.");
        ShouldBeBoth(id);
        _vera.Past.List().ShouldHaveSingleItem().Title.ShouldBe("Rectangle by Forms");
        await SaveOverAsync(result);
        (result.SavedNote, _vera.Saved.List().Count).ShouldBe(("Saved.", 2));
    }

    // The draft is all there is of that run, and it has fewer steps than the saved test.
    [Fact]
    public async Task A_run_again_with_another_way_that_couldnt_be_kept_leaves_a_draft_of_no_saved_test()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "click Shapes")));
        var id = await RanSavedAsync();
        _vera.Session.Run = (plan, _, _) => Task.FromResult(new TestResult(Verdict.Passed, false,
            [new TestStep(plan.Steps[0], null), new TestStep(plan.Steps[1], null) { Replaced = true }], null));
        var past = Path.Combine(_vera.FolderPath, "tests");
        Directory.Delete(past, recursive: true);
        await File.WriteAllTextAsync(past, "", TestContext.Current.CancellationToken);

        await FlowTests.RunToEndAsync(_app, ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync);
        _app.KeepDraft();

        var draft = _vera.Saved.List().Where(t => t.IsDraft).ShouldHaveSingleItem();
        draft.Steps.ShouldBe(["click Insert"]);
        draft.DraftOf.ShouldBeNull();
        _vera.Saved.Find(id)!.Steps.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("Run again on the result")]
    [InlineData("Run again on the past result")]
    [InlineData("Change the steps on the result")]
    [InlineData("Change the steps on the past result")]
    public async Task A_result_with_another_way_goes_on_as_a_new_test(string from)
    {
        var id = await RanAnotherWayAsync();
        var result = from.EndsWith("past result", StringComparison.Ordinal) ? await OpenPastAsync() : (ResultViewModel)_app.Page!;
        if (from == "Run again on the result")
        {
            await FlowTests.RunToEndAsync(_app, result.RunAgainCommand.RunAsync);
        }
        else
        {
            await (from.StartsWith("Run again", StringComparison.Ordinal) ? result.RunAgainCommand : result.ChangeStepsCommand).RunAsync();
            var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
            _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();
        }

        await SaveAsync((ISavablePage)_app.Page!, starts: "Rectangle", name: "Rectangle by Forms");

        ShouldBeBoth(id);
    }

    // Saved again as it ran: the time is newer, the test is the same.
    [Fact]
    public async Task An_old_run_goes_on_in_its_saved_test_when_only_the_time_is_newer()
    {
        var id = await RanSavedAsync();
        _vera.Saved.Save(_vera.Saved.Find(id)! with { When = DateTimeOffset.Now, Note = "Another way there.", LeftOut = ["It is red"], Talk = [] });
        await _app.PastCommand.RunAsync();

        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();

        (_app.Keeper.SavedId, _app.Keeper.SavedName).ShouldBe((id, "Rectangle"));
    }

    [Fact]
    public async Task A_test_that_has_to_be_written_again_isnt_unsaved_either()
    {
        _app.PickApp();
        _vera.Past.Save(new PastTest("Insert a rectangle", "Word", Earlier, "Inconclusive", [new PastStep("click Insert", null, null, null)], true, Unfinished: true));
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();

        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeFalse();
        write.Text += " in red";
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
    }

    // They have to be written again, but until then they are what the tester kept, also one that isn't a step yet.
    [Fact]
    public async Task Steps_of_a_run_that_stopped_early_stay_in_the_saved_test_until_there_are_new_ones()
    {
        var steps = await StoppedEarlyAsync(async steps =>
        {
            await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
            await steps.AddCommand.RunAsync();
            steps.Steps[2].Text = "dance wildly";
        });
        var before = _vera.Saved.List().ShouldHaveSingleItem();
        before.Steps.ShouldBe(["click Insert", "expect the rectangle", "dance wildly"]);

        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        (write.HasStepsBefore, _app.Keeper.IsUnsaved(write.Snapshot())).ShouldBe((false, false));
        write.Text += " in red";
        await SaveOverAsync(write);

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.Id, saved.What, saved.LookAgain, saved.Note).ShouldBe((before.Id, "Insert a rectangle in red", true, "First the way there."));
        saved.Steps.ShouldBe(before.Steps);
        saved.LeftOut.ShouldBe(["It is red"]);
        write.Snapshot()!.LeftOut.ShouldBe(saved.LeftOut);
        saved.Sheet!.PassesWhen.ShouldHaveSingleItem().Text.ShouldBe("A rectangle is shown");
        await write.MakeStepsCommand.RunAsync();
        _app.Page.ShouldBeOfType<StepsViewModel>().Snapshot().Steps.ShouldBe(["click Insert", "expect the rectangle"]);
    }

    // Nobody can look into the file right now, and the run has steps too.
    [Fact]
    public async Task The_steps_stay_also_when_the_saved_test_cant_be_read_for_a_moment()
    {
        await StoppedEarlyAsync();
        await _app.PastCommand.RunAsync();
        using (Lock(_vera.Saved.List()[0].Id!))
        {
            await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();
        }

        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text += " in red";
        await SaveOverAsync(write);

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.What, saved.LookAgain).ShouldBe(("Insert a rectangle in red", true));
        saved.Steps.ShouldBe(["click Insert", "expect the rectangle"]);
    }

    // Then this run is another test, and those steps aren't its own.
    [Fact]
    public async Task A_run_that_stopped_early_doesnt_take_newer_steps()
    {
        await StoppedEarlyAsync();
        ChangeSaved(_vera.Saved.List()[0].Id!);
        await _app.PastCommand.RunAsync();

        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();

        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Snapshot()!.Steps.ShouldBeEmpty();
        _app.Keeper.SavedId.ShouldBeNull();
    }

    // The name of a test that was saved elsewhere since stays as it is there.
    [Fact]
    public async Task A_new_name_given_elsewhere_stays()
    {
        var write = await WritingAsync("Insert a rectangle");
        await SaveAsync(write);
        _vera.Saved.Save(_vera.Saved.List()[0] with { Name = "Red rectangle" });

        await write.SaveCommand.RunAsync();

        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe("Red rectangle");
    }

    // The last one is half an emoji, as cutting a text can leave it.
    [Fact]
    public async Task Any_name_and_text_can_be_saved()
    {
        foreach (var (text, kept) in new[] { ("<script>alert(\"x\")</script>", null), ("C:\\new\\..\\test: 😀 „ă”", null), ("a😀"[..2], "a\ufffd") })
        {
            var write = await WritingAsync(text);
            var saving = write.SaveCommand.RunAsync();
            _app.Question!.Close(Reply.Yes);
            await saving;

            (write.SavedNote, write.SaveProblem).ShouldBe(($"Saved as “{text}”. You find it under Saved tests.", null));
            var saved = _vera.Saved.Find(_app.Keeper.SavedId).ShouldNotBeNull();
            (saved.Name, saved.What).ShouldBe((kept ?? text, kept ?? text));
        }
    }

    [Theory]
    [InlineData("Insert a rectangle", "Insert a rectangle")]
    [InlineData("\r\n  Open Word \r\nand draw", "Open Word")]
    [InlineData("  ", "")]
    public void The_name_starts_as_the_first_line(string what, string name) => AppViewModel.NameFor(new SavedTest("", "Word", default, what)).ShouldBe(name);

    [Fact]
    public void The_name_is_the_first_task_and_never_too_long()
    {
        static string NameOf(string what) => AppViewModel.NameFor(new SavedTest("", "Word", default, what));

        AppViewModel.NameFor(new SavedTest("", "Word", default, "the second one") { Asked = ["Insert a rectangle", "in red"] }).ShouldBe("Insert a rectangle");
        NameOf(new string('a', 80)).ShouldBe(new string('a', 80));
        NameOf(new string('a', 2000)).ShouldBe(new string('a', 80) + "…");
        NameOf(new string('a', 79) + " b").ShouldBe(new string('a', 79) + "…");

        // An emoji is two characters, and half of one is none.
        NameOf(new string('a', 79) + "😀b").ShouldBe(new string('a', 79) + "…");
    }

    private async Task<WriteTestViewModel> WritingAsync(string text)
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text = text;
        return write;
    }

    private async Task<StepsViewModel> StepsAsync()
    {
        await (await WritingAsync("Insert a rectangle")).MakeStepsCommand.RunAsync();
        return _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    private Task RunAsync(StepsViewModel steps) => FlowTests.RunToEndAsync(_app, steps.RunCommand.RunAsync);

    /// <summary>Saved as "Rectangle" and run.</summary>
    /// <returns>The saved test's Id.</returns>
    private async Task<string> RanSavedAsync()
    {
        var steps = await StepsAsync();
        await SaveAsync(steps);
        await RunAsync(steps);
        return _vera.Saved.List().ShouldHaveSingleItem().Id!;
    }

    /// <summary>Saved as "Rectangle" and run, but VERA took another way from the second step on.</summary>
    /// <returns>The saved test's Id.</returns>
    private Task<string> RanAnotherWayAsync()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "click Shapes", "expect the rectangle")));
        _vera.Session.Run = (plan, _, _) =>
        {
            _vera.Session.Run = (again, _, _) => Task.FromResult(FakeSession.Passed(again));
            var other = FakeSession.Steps("click Forms")[0];
            return Task.FromResult(new TestResult(Verdict.Passed, false,
                [
                    new TestStep(plan.Steps[0], FakeSession.Done(1, plan.Steps[0])),
                    new TestStep(plan.Steps[1], FakeSession.Done(2, plan.Steps[1]) with { Outcome = StepOutcome.NotDone }) { Replaced = true },
                    new TestStep(other, FakeSession.Done(3, other)),
                ], null));
        };
        return RanSavedAsync();
    }

    /// <summary>"Rectangle" as it was planned, and the way VERA took under a name of its own.</summary>
    private void ShouldBeBoth(string id) => _vera.Saved.List().Select(t => (t.Id == id, t.Name, string.Join(", ", t.Steps))).ShouldBe(
        [(true, "Rectangle", "click Insert, click Shapes, expect the rectangle"), (false, "Rectangle by Forms", "click Insert, click Forms")], ignoreOrder: true);

    /// <summary>Saved as "Rectangle" and run, but VERA stopped before it wrote the last steps.</summary>
    /// <param name="change">What the tester does with the steps before saving them. Rows after the second are taken out again for the run.</param>
    private async Task<StepsViewModel> StoppedEarlyAsync(Func<StepsViewModel, Task>? change = null)
    {
        ProposeWithSheet(more: true);
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Verdict = Verdict.Inconclusive, Sheet = plan.Sheet, Unfinished = plan.LookAgain });
        var steps = await StepsAsync();
        await (change?.Invoke(steps) ?? Task.CompletedTask);
        await SaveAsync(steps);
        while (steps.Steps.Count > 2)
        {
            await steps.Steps[2].DeleteCommand.RunAsync();
        }

        await RunAsync(steps);
        return steps;
    }

    /// <summary>As another window does it.</summary>
    private void ChangeSaved(string id) => _vera.Saved.Save(_vera.Saved.Find(id)! with { Steps = ["click File", "expect the rectangle"], When = DateTimeOffset.Now });

    /// <param name="number">Counted from the newest, which is 0.</param>
    private async Task<ResultViewModel> OpenPastAsync(int number = 0)
    {
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[number].OpenCommand.RunAsync();
        return _app.Page.ShouldBeOfType<ResultViewModel>();
    }

    /// <summary>VERA understands two conditions, and says why the first steps are there. A run keeps what was understood.</summary>
    private void ProposeWithSheet(bool more = false)
    {
        var sheet = new TaskSheet("A rectangle is inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"]), new PassCondition("It is red", [])], []);
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle")) { Sheet = sheet, Note = "First the way there.", More = more });
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Sheet = plan.Sheet });
    }

    /// <summary>As another program that has the file open.</summary>
    private FileStream Lock(string id) => new(Path.Combine(_vera.FolderPath, "saved", id + ".json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    /// <summary>Where no name is asked for: a question nobody answers would wait for ever.</summary>
    private async Task SaveOverAsync(ISavablePage page)
    {
        var saving = page.SaveCommand.RunAsync();
        _app.HasQuestion.ShouldBeFalse();
        await saving;
    }

    private async Task SaveAsync(ISavablePage page, string? starts = null, string name = "Rectangle")
    {
        var saving = page.SaveCommand.RunAsync();
        var question = _app.Question.ShouldNotBeNull();
        question.Name.ShouldBe(starts ?? question.Name);
        question.Name = name;
        question.Close(Reply.Yes);
        await saving;
    }
}
