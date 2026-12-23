using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>Another test takes the place of the one being made only after the tester said what to do with it.</summary>
public sealed class LeaveTests : IDisposable
{
    private const string Text = "Insert a rectangle";

    private static readonly RunningAppInfo Opera = new(8, "opera.exe", "Cats");

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public LeaveTests() => _app = _vera.NewApp();

    public static TheoryData<string> Ways => ["Back", "the offer", "Run again", "a new test", "something else after a past result"];

    private string SavedFolder => Path.Combine(_vera.FolderPath, "saved");

    public void Dispose() => _vera.Dispose();

    [Theory]
    [MemberData(nameof(Ways))]
    public async Task Save_saves_it_and_goes(string way)
    {
        await WritingAsync(Text + "\nand check it");
        var leave = await ReadyAsync(way);

        var leaving = leave();
        var question = _app.Question.ShouldNotBeNull();
        question.Text.ShouldBe("Save this test before you leave it?");
        (question.Yes, question.No, question.Stay, question.Name).ShouldBe(("Save", "Don't save", "Stay here", Text));
        question.Name = " Rectangle ";
        question.Close(Reply.Yes);
        await leaving;

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.Name, saved.What, saved.IsDraft).ShouldBe(("Rectangle", Text + "\nand check it", false));
        ShouldHaveLeft(way);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public async Task Dont_save_goes_and_nothing_is_saved(string way)
    {
        var write = await WritingAsync(Text);
        _app.Keeper.KeepDraft(write.Snapshot());

        await AnswerAsync(await ReadyAsync(way), Reply.No);

        _vera.Saved.List().ShouldBeEmpty();
        ShouldHaveLeft(way);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public async Task Stay_here_changes_nothing(string way)
    {
        var write = await WritingAsync(Text);
        _app.Keeper.KeepDraft(write.Snapshot());
        var leave = await ReadyAsync(way);
        var (page, offer, opened) = (_app.Page, _app.Offer, _vera.Opened);

        await AnswerAsync(leave, Reply.Stay);

        (_app.Page, _app.Offer, _vera.Opened).ShouldBe((page, offer, opened));
        _app.CanUsePage.ShouldBeTrue();
        await ShouldStillBeThereAsync(write);
    }

    // The offer isn't here: an empty page changes to the other app by itself.
    [Theory]
    [InlineData("Back")]
    [InlineData("Run again")]
    [InlineData("a new test")]
    [InlineData("something else after a past result")]
    public async Task Nothing_written_is_left_without_a_question(string way)
    {
        await WritingAsync("  ");

        await LeaveAsync(await ReadyAsync(way));

        ShouldHaveLeft(way);
    }

    [Fact]
    public async Task An_untouched_past_test_is_left_without_a_question()
    {
        _app.PickApp();
        await LeaveAsync(await ReadyAsync("Run again"));

        // Also from its text, where Back from the steps leads.
        await ((StepsViewModel)_app.Page!).BackCommand.RunAsync();
        await LeaveAsync(((WriteTestViewModel)_app.Page!).BackCommand.RunAsync);
        _app.Page.ShouldBeOfType<PickAppViewModel>();

        await (await ReadyAsync("Run again", ran: true))();
        ((StepsViewModel)_app.Page!).Steps[0].Text = "click File";
        await AnswerAsync(_app.NewTestAsync, Reply.No);
        _app.Page.ShouldBeOfType<PickAppViewModel>();
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public async Task A_saved_test_is_left_without_a_question_until_it_changes(string way)
    {
        var write = await WritingAsync(Text);
        await SaveAsync(write, "Rectangle");

        write.Text += " in red";
        var leave = await ReadyAsync(way);
        await AnswerAsync(leave, Reply.Stay);
        await _app.TestCommand.RunAsync();
        write.Text = Text;

        await LeaveAsync(await ReadyAsync(way, ran: true));

        ShouldHaveLeft(way);
        _vera.Saved.List().ShouldHaveSingleItem().What.ShouldBe(Text);
    }

    [Fact]
    public async Task A_changed_saved_test_is_saved_over_with_the_name_from_the_box()
    {
        var write = await WritingAsync(Text);
        await SaveAsync(write, "Rectangle");
        var id = _app.Keeper.SavedId;
        write.Text += " in red";

        // Another window gave it another name.
        _vera.Saved.Save(_vera.Saved.Find(id)! with { Name = "Box" });
        var leaving = write.BackCommand.RunAsync();
        _app.Question!.Name.ShouldBe("Box");
        _app.Question.Name = "Red rectangle";
        _app.Question.Close(Reply.Yes);
        await leaving;

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.Id, saved.Name, saved.What).ShouldBe((id, "Red rectangle", Text + " in red"));
    }

    [Fact]
    public async Task The_question_can_say_why_it_is_asked()
    {
        var write = await WritingAsync(Text);

        var leaving = _app.MayLeaveTestAsync("Save this test before VERA closes?");
        _app.Question!.Text.ShouldBe("Save this test before VERA closes?");
        _app.Question.Close(Reply.No);

        (await leaving).ShouldBeTrue();
        _app.Page.ShouldBeSameAs(write);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public async Task When_saving_fails_the_test_stays(string way)
    {
        var write = await WritingAsync(Text);
        var leave = await ReadyAsync(way);
        Directory.CreateDirectory(_vera.FolderPath);
        File.WriteAllText(SavedFolder, "");

        await AnswerAsync(leave, Reply.Yes);

        _app.Page.ShouldBeSameAs(write);
        write.Text.ShouldBe(Text);
        write.SaveProblem.ShouldNotBeNull().ShouldStartWith("VERA couldn't save the test: ");
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();

        // It says so only until it works.
        File.Delete(SavedFolder);
        await AnswerAsync(() => _app.MayLeaveTestAsync(), Reply.Yes);
        write.SaveProblem.ShouldBeNull();
    }

    // The text goes on with the model that is chosen now, on a page of its own.
    [Fact]
    public async Task When_saving_fails_the_page_with_the_new_model_says_so()
    {
        var write = await WritingAsync(Text);
        await _app.SettingsCommand.RunAsync();
        _vera.Settings = new UserSettings(SelectedProfile: FakeVera.Local.ProfileName);
        var leave = await ReadyAsync("Run again");
        File.WriteAllText(SavedFolder, "");

        await AnswerAsync(leave, Reply.Yes);

        var now = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        now.ShouldNotBeSameAs(write);
        (now.Text, now.SaveProblem is null).ShouldBe((Text, false));
    }

    // "Don't save" was said for a test that then takes no other one's place.
    [Theory]
    [InlineData("the offer")]
    [InlineData("Run again")]
    public async Task When_the_other_app_doesnt_open_the_test_is_still_unsaved(string way)
    {
        var write = await WritingAsync(Text);
        _app.Keeper.KeepDraft(write.Snapshot());
        var leave = await ReadyAsync(way);
        _vera.Opening = () => throw new InvalidOperationException("Gone.");

        await Should.ThrowAsync<InvalidOperationException>(() => AnswerAsync(leave, Reply.No));

        await ShouldStillBeThereAsync(write);
        await AnswerAsync(write.BackCommand.RunAsync, Reply.No);
        _vera.Saved.List().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_app_that_isnt_open_is_told_before_any_question()
    {
        var write = await WritingAsync(Text);
        var leave = await ReadyAsync("Run again");
        _vera.Running.Clear();

        await LeaveAsync(leave);

        ((PastTestsViewModel)_app.Page!).Notice.ShouldBe("Word isn't open. Open Word first, then choose Run again.");
        await ShouldStillBeThereAsync(write);
    }

    [Fact]
    public async Task An_answered_question_of_VERA_isnt_thrown_away_by_the_icon()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") });
        var write = await WritingAsync(Text);
        await write.MakeStepsCommand.RunAsync();
        write.Text = "";

        await _app.OpenFromIconAsync(Opera);

        _app.Page.ShouldBeSameAs(write);
        _app.Offer.ShouldBe(Opera);
        await AnswerAsync(_app.TakeOfferCommand.RunAsync, Reply.Stay);
        write.Snapshot()!.Asked.ShouldBe([Text]);
    }

    [Fact]
    public async Task Changed_steps_are_there_again_after_Back()
    {
        var steps = await ChangedStepsAsync();
        steps.Snapshot().Steps.ShouldBe(["click File", "expect the rectangle", "press enter"]);
        await SaveAsync(steps, "Rectangle");

        await steps.BackCommand.RunAsync();
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();

        (write.Text, write.HasStepsBefore).ShouldBe((Text, true));
        write.Snapshot()!.Steps.ShouldBe(steps.Snapshot().Steps);
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeFalse();
        await write.StepsAgainCommand.RunAsync();
        _app.Page.ShouldBeSameAs(steps);
        steps.Steps.Select(s => s.Text).ShouldBe(["click File", "expect the rectangle", "press enter"]);
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();
    }

    [Fact]
    public async Task A_new_text_goes_with_the_steps_there_are()
    {
        var steps = await ChangedStepsAsync();
        await SaveAsync(steps, "Rectangle");
        await steps.BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;

        write.Text = Text + " in red\n";
        write.HasStepsBefore.ShouldBeTrue();
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
        await write.SaveCommand.RunAsync();

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        saved.What.ShouldBe(Text + " in red");
        saved.Steps.ShouldBe(["click File", "expect the rectangle", "press enter"]);
        await write.StepsAgainCommand.RunAsync();
        (steps.Name, steps.SavedNote).ShouldBe((Text + " in red", null));
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();
    }

    // An empty name for steps that are there helps nobody.
    [Fact]
    public async Task Steps_keep_their_name_when_the_text_is_deleted()
    {
        var steps = await ChangedStepsAsync();
        await steps.BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;

        write.Text = " ";

        write.Snapshot()!.What.ShouldBe(Text);
        await write.StepsAgainCommand.RunAsync();
        steps.Name.ShouldBe(Text);
    }

    [Fact]
    public async Task New_steps_take_the_place_of_the_ones_before()
    {
        var before = await ChangedStepsAsync();
        await before.BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;

        // A question of VERA's isn't new steps.
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") });
        await write.MakeStepsCommand.RunAsync();
        write.Text = "the open one";
        (write.HasStepsBefore, write.Snapshot()!.Steps.Count, write.Snapshot()!.Asked.Single()).ShouldBe((true, 3, Text));
        await write.StepsAgainCommand.RunAsync();
        before.Name.ShouldBe(Text);
        _app.Show(write);

        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Shapes")));
        await write.MakeStepsCommand.RunAsync();

        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        steps.ShouldNotBeSameAs(before);
        await steps.BackCommand.RunAsync();
        ((WriteTestViewModel)_app.Page!).Snapshot()!.Steps.ShouldBe(["click Shapes"]);
    }

    [Fact]
    public async Task While_VERA_works_the_steps_before_wait()
    {
        await (await ChangedStepsAsync()).BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        var reply = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => reply.Task;
        var told = 0;
        write.StepsAgainCommand.CanExecuteChanged += (_, _) => told++;

        var making = write.MakeStepsCommand.RunAsync();

        write.StepsAgainCommand.CanExecute().ShouldBeFalse();
        told.ShouldBeGreaterThan(0);
        reply.SetResult(new StepProposal("", []));
        await making;
        write.StepsAgainCommand.CanExecute().ShouldBeTrue();
    }

    [Fact]
    public async Task Without_steps_there_are_none_to_go_back_to()
    {
        var write = await WritingAsync(Text);

        write.HasStepsBefore.ShouldBeFalse();
        write.StepsAgainCommand.CanExecute().ShouldBeFalse();
    }

    [Fact]
    public async Task The_steps_before_go_on_with_a_new_model()
    {
        await (await ChangedStepsAsync()).BackCommand.RunAsync();

        await ChangeTheModelAsync();

        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        await write.StepsAgainCommand.RunAsync();
        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        steps.Steps[0].Text.ShouldBe("click File");
        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        (_vera.Session.Plans.Count, _vera.Reopened!.Plans.Count).ShouldBe((0, 1));
    }

    // Only the model that wrote them knows how they go on. Nobody changed anything, so they are not lost and nobody is asked.
    [Theory]
    [InlineData("a new model, from the text")]
    [InlineData("a new model, from the steps")]
    [InlineData("the app was opened again")]
    public async Task Steps_that_look_again_cant_be_gone_back_to_when_their_session_is_gone(string why)
    {
        var steps = await ChangedStepsAsync(more: true);
        await SaveAsync(steps, "Rectangle");
        switch (why)
        {
            case "the app was opened again":
                _vera.Running[0] = FakeVera.Word with { ProcessId = 99 };
                await steps.RunCommand.RunAsync();
                break;
            case "a new model, from the steps":
                await ChangeTheModelAsync();
                break;
            default:
                await steps.BackCommand.RunAsync();
                ((WriteTestViewModel)_app.Page!).HasStepsBefore.ShouldBeTrue();
                await ChangeTheModelAsync();
                break;
        }

        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        (write.HasStepsBefore, write.StepsAgainCommand.CanExecute()).ShouldBe((false, false));
        await LeaveAsync(write.BackCommand.RunAsync);
        _vera.Saved.List().ShouldHaveSingleItem().Steps.Count.ShouldBe(3);
    }

    private async Task<WriteTestViewModel> WritingAsync(string text)
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = text;
        return write;
    }

    /// <summary>VERA's steps, where the tester changed the first and added a third.</summary>
    private async Task<StepsViewModel> ChangedStepsAsync(bool more = false)
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle")) { More = more });
        await (await WritingAsync(Text)).MakeStepsCommand.RunAsync();
        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        steps.Steps[0].Text = "click File";
        await steps.AddCommand.RunAsync();
        steps.Steps[2].Text = "press enter";
        return steps;
    }

    private async Task ChangeTheModelAsync()
    {
        await _app.SettingsCommand.RunAsync();
        _vera.Settings = new UserSettings(SelectedProfile: FakeVera.Local.ProfileName);
        _vera.NewSessions = true;
        await _app.TestCommand.RunAsync();
    }

    private async Task SaveAsync(SavablePage page, string name)
    {
        var saving = page.SaveCommand.RunAsync();
        _app.Question!.Name = name;
        _app.Question.Close(Reply.Yes);
        await saving;
    }

    /// <summary>One press before the test is left.</summary>
    /// <param name="ran">The past test is there already.</param>
    private async Task<Func<Task>> ReadyAsync(string way, bool ran = false)
    {
        switch (way)
        {
            case "Back":
                return ((WriteTestViewModel)_app.Page!).BackCommand.RunAsync;
            case "the offer":
                await _app.OpenFromIconAsync(Opera);
                return _app.TakeOfferCommand.RunAsync;
            case "a new test":
                return _app.NewTestAsync;
        }

        if (!ran)
        {
            _vera.Past.Save(new PastTest("Insert a circle", "Word", DateTimeOffset.Now, "Passed", [new PastStep("click Shapes", "Done", null, null)], true));
        }

        await _app.PastCommand.RunAsync();
        var row = ((PastTestsViewModel)_app.Page!).Past.Single(p => p.Name == "Insert a circle");
        if (way == "Run again")
        {
            return row.AgainCommand.RunAsync;
        }

        await row.OpenCommand.RunAsync();
        return ((ResultViewModel)_app.Page!).NewTestCommand.RunAsync;
    }

    private void ShouldHaveLeft(string way)
    {
        switch (way)
        {
            case "the offer":
                var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
                (write.App, write.Text).ShouldBe((Opera, ""));
                break;
            case "Run again":
                _app.Page.ShouldBeOfType<StepsViewModel>().Name.ShouldBe("Insert a circle");
                break;
            default:
                _app.Page.ShouldBeOfType<PickAppViewModel>();
                break;
        }
    }

    /// <summary>With its text and its draft, and not saved.</summary>
    private async Task ShouldStillBeThereAsync(WriteTestViewModel write)
    {
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(write);
        write.Text.ShouldBe(Text);
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
        _vera.Saved.List().ShouldAllBe(t => t.IsDraft && t.What == Text);
    }

    private async Task AnswerAsync(Func<Task> leave, Reply reply)
    {
        var leaving = leave();
        _app.Question.ShouldNotBeNull().Close(reply);
        await leaving;
    }

    /// <summary>Where nothing is asked: a question nobody answers would wait for ever.</summary>
    private async Task LeaveAsync(Func<Task> leave)
    {
        var leaving = leave();
        _app.HasQuestion.ShouldBeFalse();
        await leaving;
    }
}
