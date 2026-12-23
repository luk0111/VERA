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
    private const string Closing = "Save this test before VERA closes?";
    private const string Eighty = "A rectangle in the first document, filled with red, and then a circle beside it,";

    private static readonly RunningAppInfo Opera = new(8, "opera.exe", "Cats");

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public LeaveTests() => _app = _vera.NewApp();

    public static TheoryData<string> Ways => ["Back", "the offer", "Run again", "a new test", "something else after a past result"];

    public static MatrixTheoryData<string, Reply> WaysToGo => new(Ways.Select(w => w.Data), [Reply.Yes, Reply.No]);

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
        question.Text.ShouldBe(way is "Run again" or "something else after a past result"
            ? $"“{Text}” isn't saved. Save it before you leave it?"
            : "Save this test before you leave it?");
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

    // Another name is another test: the saved one stays as it was.
    [Theory]
    [InlineData("Box", true)]
    [InlineData(" Box ", true)]
    [InlineData("box", false)]
    [InlineData("Red rectangle", false)]
    public async Task A_changed_saved_test_is_saved_over_only_under_its_own_name(string name, bool isOver)
    {
        var write = await WritingAsync(Text);
        await SaveAsync(write, "Rectangle");
        var id = _app.Keeper.SavedId;
        write.Text += " in red";

        // Another window gave it another name.
        _vera.Saved.Save(_vera.Saved.Find(id)! with { Name = "Box" });
        var leaving = write.BackCommand.RunAsync();
        _app.Question!.Name.ShouldBe("Box");
        _app.Question.Name = name;
        _app.Question.Close(Reply.Yes);
        await leaving;

        _app.Page.ShouldBeOfType<PickAppViewModel>();
        _vera.Saved.List().Select(t => (t.Id == id, t.Name, t.What)).ShouldBe(
            isOver ? [(true, "Box", Text + " in red")] : [(true, "Box", Text), (false, name, Text + " in red")], ignoreOrder: true);
    }

    // The tester doesn't see the test behind Settings or a list of others.
    [Theory]
    [InlineData(Text + "\nand check it", null, Text)]
    [InlineData(Text, "Rectangle", "Rectangle")]
    [InlineData(Text, Eighty + " and so on", Eighty + "…")]
    public async Task On_another_page_the_question_says_which_test_it_is_about(string text, string? saved, string says)
    {
        var write = await WritingAsync(text);
        if (saved is not null)
        {
            await SaveAsync(write, saved);
            write.Text += " in red";
        }

        await _app.SettingsCommand.RunAsync();
        await AskedAsync($"“{says}” isn't saved. Save it before you leave it?", _app.NewTestAsync);
        await AskedAsync($"“{says}” isn't saved. Save it before VERA closes?", _app.MayCloseAsync);

        await _app.TestCommand.RunAsync();
        await AskedAsync("Save this test before you leave it?", _app.NewTestAsync);
        await AskedAsync(Closing, _app.MayCloseAsync);

        async Task AskedAsync(string question, Func<Task> leave)
        {
            var leaving = leave();
            _app.Question.ShouldNotBeNull().Text.ShouldBe(question);
            _app.Question.Close(Reply.Stay);
            await leaving;
        }
    }

    [Fact]
    public async Task The_question_can_say_why_it_is_asked()
    {
        var write = await WritingAsync(Text);

        var leaving = _app.MayLeaveTestAsync(closes: true);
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
        _vera.BlockSaving();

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
        _vera.BlockSaving();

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

    // Closing VERA's window asks too, also while the question of a press is still open.
    [Theory]
    [MemberData(nameof(WaysToGo))]
    public async Task A_test_that_may_go_is_not_asked_about_twice(string way, Reply reply)
    {
        await WritingAsync(Text);
        var leaving = (await ReadyAsync(way))();
        var closing = _app.MayLeaveTestAsync(closes: true);
        var asked = QuestionsFromNow();

        _app.Question!.Close(reply);

        await ShouldGoUnaskedAsync(closing);
        await leaving;
        asked.ShouldBeEmpty();
        _vera.Saved.List().Count.ShouldBe(reply == Reply.Yes ? 1 : 0);
        ShouldHaveLeft(way);
    }

    // "Stay here" was only about what the first one was leaving for.
    [Fact]
    public async Task After_Stay_here_the_next_one_still_asks()
    {
        var write = await WritingAsync(Text);
        var leaving = write.BackCommand.RunAsync();
        var closing = _app.MayLeaveTestAsync(closes: true);

        _app.Question!.Close(Reply.Stay);
        await leaving;

        await FlowTests.Until(() => _app.Question?.Text == Closing);
        _app.Question!.Close(Reply.Stay);
        (await closing).ShouldBeFalse();
        await ShouldStillBeThereAsync(write);
    }

    // Any other question can be open first.
    [Theory]
    [InlineData("", null)]
    [InlineData(Text + " in red", Text + " in red")]
    public async Task What_is_asked_about_is_the_test_as_it_is_when_the_question_comes(string text, string? saved)
    {
        var write = await WritingAsync(Text);
        var other = _app.AskAsync("Go ahead?", ct: TestContext.Current.CancellationToken);
        var closing = _app.MayLeaveTestAsync(closes: true);
        write.Text = text;

        _app.Question!.Close(Reply.No);
        await other;

        await FlowTests.Until(() => closing.IsCompleted || _app.Question?.Text == Closing);
        _app.HasQuestion.ShouldBe(saved is not null);
        _app.Question?.Close(Reply.Yes);
        (await closing).ShouldBeTrue();
        _vera.Saved.List().Select(t => t.What).SingleOrDefault().ShouldBe(saved);
    }

    [Fact]
    public async Task A_test_just_saved_with_a_name_is_not_asked_about()
    {
        var write = await WritingAsync(Text);
        var saving = write.SaveCommand.RunAsync();
        var closing = _app.MayLeaveTestAsync(closes: true);

        _app.Question!.Close(Reply.Yes);

        await ShouldGoUnaskedAsync(closing);
        await saving;
        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe(Text);
    }

    [Fact]
    public async Task While_the_test_is_being_left_another_press_does_nothing()
    {
        await WritingAsync(Text);
        await ReadyAsync("Run again");
        _vera.Past.Save(new PastTest("Insert a line", "Word", DateTimeOffset.Now, "Passed", [new PastStep("click Lines", "Done", null, null)], true));
        await _app.HomeCommand.RunAsync();
        await _app.PastCommand.RunAsync();
        var past = ((PastTestsViewModel)_app.Page!).Past;
        var (circle, line) = (past.Single(p => p.Name == "Insert a circle"), past.Single(p => p.Name == "Insert a line"));
        var opened = new TaskCompletionSource();
        _vera.Opening = () => opened.Task;

        var leaving = circle.AgainCommand.RunAsync();
        var asked = QuestionsFromNow();
        line.AgainCommand.RunAsync().IsCompleted.ShouldBeTrue();
        _app.Question!.Close(Reply.No);
        await FlowTests.Until(() => _vera.Opened == 2);

        // The answer is given, and the page of the next test isn't there yet.
        (_app.IsOpening, _app.CanUsePage, _app.PastCommand.CanExecute(), _app.TestCommand.CanExecute()).ShouldBe((true, false, false, false));
        line.AgainCommand.RunAsync().IsCompleted.ShouldBeTrue();
        await ShouldGoUnaskedAsync(_app.MayLeaveTestAsync(closes: true));

        opened.SetResult();
        await leaving;
        asked.ShouldBeEmpty();
        (_app.IsOpening, _vera.Opened).ShouldBe((false, 2));
        _app.Page.ShouldBeOfType<StepsViewModel>().Name.ShouldBe("Insert a circle");
    }

    [Fact]
    public async Task Save_is_for_the_test_in_the_question_also_when_another_one_opened_since()
    {
        var write = await WritingAsync(Text);
        await SaveAsync(write, "Rectangle");
        var rectangle = _app.Keeper.SavedId;
        write.Text += " in red";
        var circle = _vera.Saved.Save(new SavedTest("Circle", "Word", DateTimeOffset.Now.AddDays(-1), "Insert a circle") { Steps = ["click Shapes"] });

        var closing = _app.MayLeaveTestAsync(closes: true);
        var plan = new TestPlan(FakeSession.Steps("click Shapes"), LookAgain: false, ProposedByVera: true);
        _app.GoOn(
            new PastTest("Insert a circle", "Word", DateTimeOffset.Now, "Passed", [new PastStep("click Shapes", "Done", null, null)], true) { SavedId = circle.Id, Title = "Circle", File = "circle.json" },
            new Conversation(), new StepsViewModel(_app, _vera.Session, "Insert a circle", plan));
        _app.Question!.Close(Reply.Yes);
        (await closing).ShouldBeTrue();

        var (saved, other) = (_vera.Saved.Find(rectangle)!, _vera.Saved.Find(circle.Id)!);
        (saved.Name, saved.What).ShouldBe(("Rectangle", Text + " in red"));
        (other.Name, other.What, other.Steps.Count, _vera.Saved.List().Count).ShouldBe(("Circle", "Insert a circle", 1, 2));
        (_app.Keeper.SavedId, _app.Keeper.IsUnsaved(((StepsViewModel)_app.Page!).Snapshot())).ShouldBe((circle.Id, false));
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
        await MakeNewStepsAsync(write);
        write.Text = "the open one";
        (write.HasStepsBefore, write.Snapshot()!.Steps.Count, write.Snapshot()!.Asked.Single()).ShouldBe((true, 3, Text));
        await write.StepsAgainCommand.RunAsync();
        before.Name.ShouldBe(Text);
        _app.Show(write);

        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Shapes")));
        await MakeStepsUnaskedAsync(write);

        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        steps.ShouldNotBeSameAs(before);
        await steps.BackCommand.RunAsync();
        ((WriteTestViewModel)_app.Page!).Snapshot()!.Steps.ShouldBe(["click Shapes"]);
    }

    // What the tester wrote by hand is nowhere else.
    [Theory]
    [InlineData(Reply.No)]
    [InlineData(Reply.Yes)]
    public async Task New_steps_replace_changed_ones_only_when_the_tester_says_so(Reply reply)
    {
        var steps = await ChangedStepsAsync();
        var write = await AnsweringAsync(steps);
        await write.StepsAgainCommand.RunAsync();
        steps.Steps[0].Text = "click Shapes";
        await steps.BackCommand.RunAsync();
        var (kept, asked, talk) = (write.Snapshot()!.Steps, _vera.Session.Asked.Count, write.Talk.Count);

        var making = write.MakeStepsCommand.RunAsync();
        var question = _app.Question.ShouldNotBeNull();
        question.Text.ShouldBe("VERA writes new steps in place of the ones you changed. Go on?");
        (question.Yes, question.No, question.HasStay, question.HasName).ShouldBe(("Write new steps", "Keep my steps", false, false));
        question.Close(reply);
        await making;

        if (reply == Reply.Yes)
        {
            _app.Page.ShouldBeOfType<StepsViewModel>().Steps.Select(s => s.Text).ShouldBe(["click Insert", "expect the rectangle"]);
            return;
        }

        _app.Page.ShouldBeSameAs(write);
        (write.Text, write.Answer, write.Error, write.HasStepsBefore).ShouldBe(("the open", "Which document?", null, true));
        (_vera.Session.Asked.Count, write.Talk.Count).ShouldBe((asked, talk));
        write.Snapshot()!.Steps.ShouldBe(kept);
    }

    // Once said, it holds for those steps: VERA's question and a model that doesn't answer lead to another press.
    [Theory]
    [InlineData("VERA asks back")]
    [InlineData("the model fails")]
    public async Task New_steps_arent_asked_about_twice(string first)
    {
        await (await ChangedStepsAsync()).BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        var propose = _vera.Session.Write;
        _vera.Session.Write = first == "VERA asks back"
            ? (_, _) => Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") })
            : (_, _) => throw new InvalidOperationException("no answer");
        await MakeNewStepsAsync(write);
        _vera.Session.Write = propose;
        write.Text = "the open one";

        await MakeStepsUnaskedAsync(write);

        _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    [Fact]
    public async Task New_steps_are_asked_about_again_after_the_steps_changed_once_more()
    {
        var steps = await ChangedStepsAsync();
        var write = await AnsweringAsync(steps);
        await write.StepsAgainCommand.RunAsync();
        steps.Steps[0].Text = "click Shapes";
        await steps.BackCommand.RunAsync();

        await MakeNewStepsAsync((WriteTestViewModel)_app.Page!);

        _app.Page.ShouldBeOfType<StepsViewModel>().ShouldNotBeSameAs(steps);
    }

    [Theory]
    [InlineData("changed after Save", true)]
    [InlineData("of a draft", true)]
    [InlineData("changed and put back", false)]
    [InlineData("saved", false)]
    [InlineData("of a past test", false)]
    [InlineData("deleted", false)]
    public async Task New_steps_are_asked_about_only_when_something_would_be_lost(string before, bool isAsked)
    {
        var steps = await StepsBeforeAsync(before);
        await steps.BackCommand.RunAsync();
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text += " in red";

        var making = write.MakeStepsCommand.RunAsync();

        _app.HasQuestion.ShouldBe(isAsked);
        _app.Question?.Close(Reply.Yes);
        await making;
        _app.Page.ShouldBeOfType<StepsViewModel>().ShouldNotBeSameAs(steps);
    }

    // Half an answer is nowhere else.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_half_written_answer_is_there_again_after_the_steps(bool withNewModel)
    {
        var write = await AnsweringAsync(await ChangedStepsAsync());
        await write.StepsAgainCommand.RunAsync();
        if (withNewModel)
        {
            await ChangeTheModelAsync();
        }

        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        steps.Name.ShouldBe(Text);
        await steps.BackCommand.RunAsync();

        var again = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        (again == write).ShouldBe(!withNewModel);
        (again.Text, again.HasStepsBefore).ShouldBe(("the open", true));
        await MakeStepsUnaskedAsync(again);

        // Only the model that asked knows what is answered.
        (withNewModel ? _vera.Reopened! : _vera.Session).Asked[^1].ShouldBe(withNewModel ? Text + "\nthe open" : "the open");
        _app.Page.ShouldBeOfType<StepsViewModel>().Name.ShouldBe(Text);
    }

    [Fact]
    public async Task A_half_written_answer_behind_the_steps_is_saved_and_asked_about()
    {
        var write = await AnsweringAsync(await ChangedStepsAsync());
        await write.StepsAgainCommand.RunAsync();
        var steps = (StepsViewModel)_app.Page!;
        await SaveAsync(steps, "Rectangle");
        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.What, saved.Asked.ShouldHaveSingleItem(), saved.Steps.Count).ShouldBe(("the open", Text, 3));
        _app.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeFalse();

        await steps.BackCommand.RunAsync();
        _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeFalse();
        write.Text += " one";
        await write.StepsAgainCommand.RunAsync();

        steps.SavedNote.ShouldBeNull();
        await AnswerAsync(await ReadyAsync("Run again"), Reply.Yes);
        _vera.Saved.List().ShouldHaveSingleItem().What.ShouldBe("the open one");
    }

    [Fact]
    public async Task The_text_isnt_said_to_be_saved_when_its_steps_changed_since()
    {
        await (await ChangedStepsAsync()).BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        await SaveAsync(write, "Rectangle");
        await write.StepsAgainCommand.RunAsync();
        var steps = (StepsViewModel)_app.Page!;
        steps.Steps[0].Text = "click Shapes";

        await steps.BackCommand.RunAsync();

        ((WriteTestViewModel)_app.Page!).SavedNote.ShouldBeNull();
        _app.Keeper.IsUnsaved(((WriteTestViewModel)_app.Page!).Snapshot()).ShouldBeTrue();
    }

    // Their session writes the rest for the text it knows: "Passed" for another one would stand on something nobody tested.
    [Theory]
    [InlineData(Text + " in red", false)]
    [InlineData(" " + Text + "\n", true)]
    [InlineData(" ", true)]
    public async Task Steps_that_look_again_are_only_for_the_text_they_were_written_for(string text, bool isOffered)
    {
        await (await ChangedStepsAsync(more: true)).BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        var (shown, enabled) = (write.HasStepsBefore, write.StepsAgainCommand.CanExecute());
        (shown, enabled).ShouldBe((true, true));
        write.PropertyChanged += (_, e) => shown = e.PropertyName == nameof(write.HasStepsBefore) ? write.HasStepsBefore : shown;
        write.StepsAgainCommand.CanExecuteChanged += (_, _) => enabled = write.StepsAgainCommand.CanExecute();

        write.Text = text;

        (shown, enabled, write.HasStepsBefore).ShouldBe((isOffered, isOffered, isOffered));
        write.Snapshot()!.Steps.Count.ShouldBe(3);
        write.Text = Text;
        (shown, enabled, write.HasStepsBefore).ShouldBe((true, true, true));
    }

    [Fact]
    public async Task Steps_that_look_again_are_gone_once_their_session_was_told_something_else()
    {
        await (await ChangedStepsAsync(more: true)).BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("I can't do that.", []));
        await MakeNewStepsAsync(write);
        write.HasStepsBefore.ShouldBeTrue();

        write.Text = "Insert a circle";
        await MakeStepsUnaskedAsync(write);
        write.Text = Text;

        (write.HasStepsBefore, write.StepsAgainCommand.CanExecute()).ShouldBe((false, false));
        write.Snapshot()!.Steps.Count.ShouldBe(3);
    }

    // The question is about the same text.
    [Fact]
    public async Task Steps_that_look_again_stay_while_VERAs_question_waits()
    {
        var steps = await ChangedStepsAsync(more: true);
        var write = await AnsweringAsync(steps);

        write.HasStepsBefore.ShouldBeTrue();
        await write.StepsAgainCommand.RunAsync();

        _app.Page.ShouldBeSameAs(steps);
        steps.Name.ShouldBe(Text);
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

        var making = MakeNewStepsAsync(write);
        await FlowTests.Until(() => told > 0);

        write.StepsAgainCommand.CanExecute().ShouldBeFalse();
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
        await FlowTests.RunToEndAsync(_app, steps.RunCommand.RunAsync);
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

    private async Task<StepsViewModel> StepsBeforeAsync(string which)
    {
        switch (which)
        {
            case "of a draft":
                await SavedOpener.OpenAsync(_app, _vera.Saved.Save(new SavedTest("", "Word", DateTimeOffset.Now, Text) { Steps = ["click File"], IsDraft = true }));
                return _app.Page.ShouldBeOfType<StepsViewModel>();
            case "of a past test":
                _app.PickApp();
                _vera.Past.Save(new PastTest(Text, "Word", DateTimeOffset.Now, "Passed", [new PastStep("click File", "Done", null, null)], ProposedByVera: false));
                await _app.PastCommand.RunAsync();
                await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();
                return _app.Page.ShouldBeOfType<StepsViewModel>();
        }

        var steps = await ChangedStepsAsync();
        switch (which)
        {
            case "changed and put back":
                await steps.Steps[2].DeleteCommand.RunAsync();
                steps.Steps[0].Text = "click Insert";
                break;
            case "deleted":
                await steps.Steps[2].DeleteCommand.RunAsync();
                await steps.Steps[1].DeleteCommand.RunAsync();
                steps.Steps[0].Text = " ";
                break;
            default:
                await SaveAsync(steps, "Rectangle");
                break;
        }

        if (which == "changed after Save")
        {
            steps.Steps[0].Text = "click Shapes";
        }

        return steps;
    }

    /// <summary>For steps before that the tester changed: VERA asks about them first.</summary>
    private async Task MakeNewStepsAsync(WriteTestViewModel write)
    {
        var making = write.MakeStepsCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Close(Reply.Yes);
        await making;
    }

    /// <summary>For when VERA must not ask: a question would never be answered here.</summary>
    private async Task MakeStepsUnaskedAsync(WriteTestViewModel write)
    {
        var making = write.MakeStepsCommand.RunAsync();
        _app.HasQuestion.ShouldBeFalse();
        await making;
    }

    /// <summary>Back from the steps, VERA asked something, and the answer is half written.</summary>
    private async Task<WriteTestViewModel> AnsweringAsync(StepsViewModel steps)
    {
        await steps.BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        var propose = _vera.Session.Write;
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") });
        await MakeNewStepsAsync(write);
        _vera.Session.Write = propose;
        write.Text = "the open";
        return write;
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

    /// <summary>Every question that comes after the one that is open.</summary>
    private List<string> QuestionsFromNow()
    {
        var asked = new List<string>();
        _app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(_app.Question) && _app.Question is { } question)
            {
                asked.Add(question.Text);
            }
        };
        return asked;
    }

    /// <summary>For one that waits in line: <see cref="LeaveAsync"/> would wait for ever if it asked.</summary>
    private async Task ShouldGoUnaskedAsync(Task<bool> leaving)
    {
        await FlowTests.Until(() => leaving.IsCompleted || _app.Question?.Text.EndsWith("before VERA closes?", StringComparison.Ordinal) == true);
        leaving.IsCompleted.ShouldBeTrue();
        (await leaving).ShouldBeTrue();
    }

    /// <summary>Where nothing is asked: a question nobody answers would wait for ever.</summary>
    private async Task LeaveAsync(Func<Task> leave)
    {
        var leaving = leave();
        _app.HasQuestion.ShouldBeFalse();
        await leaving;
    }
}
