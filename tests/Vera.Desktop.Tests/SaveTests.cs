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
        var sheet = new TaskSheet("A rectangle is inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"]), new PassCondition("It is red", [])], []);
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle"), More: false) { Sheet = sheet, Note = "First the way there." });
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

        await (_app.Page switch
        {
            PastTestsViewModel past => past.Past[0].AgainCommand,
            var result => ((ResultViewModel)result!).ChangeStepsCommand,
        }).RunAsync();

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

    private async Task RunAsync(StepsViewModel steps)
    {
        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
    }

    /// <summary>Saved as "Rectangle" and run.</summary>
    /// <returns>The saved test's Id.</returns>
    private async Task<string> RanSavedAsync()
    {
        var steps = await StepsAsync();
        await SaveAsync(steps);
        await RunAsync(steps);
        return _vera.Saved.List().ShouldHaveSingleItem().Id!;
    }

    private async Task SaveAsync(ISavablePage page, string? starts = null)
    {
        var saving = page.SaveCommand.RunAsync();
        var question = _app.Question.ShouldNotBeNull();
        question.Name.ShouldBe(starts ?? question.Name);
        question.Name = "Rectangle";
        question.Close(Reply.Yes);
        await saving;
    }
}
