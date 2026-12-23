using System.Text.Json;

using Avalonia.Threading;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>The test being made is kept by itself, and a draft or a saved test opens where it was left.</summary>
[Collection(Ui.Collection)]
public sealed class DraftTests : IDisposable
{
    private const string Text = "Insert a rectangle";
    private const string WrittenAgain = "VERA has to write these steps again: it only knows how they go on while the test is open.";

    private const string Gone = "That test was deleted meanwhile.";

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public DraftTests() => _app = _vera.NewApp();

    private IReadOnlyList<SavedTest> Drafts => [.. _vera.Saved.List().Where(t => t.IsDraft)];

    /// <summary>From the result of a run to another test.</summary>
    public static TheoryData<string> WaysOn => ["Test something else", "another app", "the menu", "the front page", "a saved test", "a past test"];

    /// <summary>What the tester does to the rows, and whether they are VERA's own after that.</summary>
    public static MatrixTheoryData<bool, (string What, bool IsVERAs)> RowChanges => new(
        [true, false],
        [("nothing", true), ("that row is deleted", false), ("another row is deleted", false), ("that row is changed", false), ("another row is changed", false), ("that row is deleted and back", true)]);

    private static DateTimeOffset Yesterday => DateTimeOffset.Now.AddDays(-1);

    private string SavedFolder => Path.Combine(_vera.FolderPath, "saved");

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task What_is_written_is_kept_as_a_draft()
    {
        await WritingAsync(Text + "\nand check it");
        _app.KeepDraft();
        var draft = Drafts.ShouldHaveSingleItem();

        var again = await StartAgainAsync();
        var home = again.Page.ShouldBeOfType<HomeViewModel>();
        home.GoOnText.ShouldBe("Go on with “Insert a rectangle”");
        await home.GoOnCommand.RunAsync();

        var write = again.Page.ShouldBeOfType<WriteTestViewModel>();
        (write.App, write.Text, write.Answer, again.HasQuestion).ShouldBe((FakeVera.Word, Text + "\nand check it", null, false));

        // Still a draft, and it goes on in the same file.
        again.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
        write.Text = "Insert a circle";
        again.KeepDraft();
        var now = Drafts.ShouldHaveSingleItem();
        (now.Id, now.What).ShouldBe((draft.Id, "Insert a circle"));
    }

    [Fact]
    public async Task Without_a_draft_the_front_page_offers_nothing()
    {
        await WritingAsync(Text);
        var saving = ((WriteTestViewModel)_app.Page!).SaveCommand.RunAsync();
        _app.Question!.Close(Reply.Yes);
        await saving;

        (await StartAgainAsync()).Page.ShouldBeOfType<HomeViewModel>().GoOnText.ShouldBeNull();
    }

    [Fact]
    public async Task The_newest_draft_that_isnt_being_made_now_is_offered()
    {
        Keep("Insert a circle", daysAgo: 2);
        Keep("Insert a line", daysAgo: 1);
        await WritingAsync(Text);
        _app.KeepDraft();

        await _app.HomeCommand.RunAsync();

        _app.Page.ShouldBeOfType<HomeViewModel>().GoOnText.ShouldBe("Go on with “Insert a line”");
    }

    // A page change keeps it too, so nothing waits for the next second.
    [Fact]
    public async Task Another_page_keeps_the_draft()
    {
        await WritingAsync(Text);
        Drafts.ShouldBeEmpty();

        await _app.SettingsCommand.RunAsync();

        Drafts.ShouldHaveSingleItem().What.ShouldBe(Text);
    }

    [Fact]
    public async Task Steps_come_back_as_they_were()
    {
        var before = await StepsAsync();
        await before.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        before.Steps[0].Text = "click File";
        before.Steps[1].Text = "dance wildly";
        await before.AddCommand.RunAsync();
        _app.KeepDraft();

        var (again, page) = await GoOnAgainAsync();

        var steps = page.ShouldBeOfType<StepsViewModel>();
        steps.Steps.Select(s => s.Text).ShouldBe(["click File", "dance wildly", ""]);
        steps.Name.ShouldBe(Text);
        steps.Understood!.Conditions.ShouldHaveSingleItem().Text.ShouldBe("A rectangle is shown");
        steps.Snapshot().LeftOut.ShouldBe(["It is red"]);
        again.Talk.Lines.Select(l => l.Text).ShouldBe(_app.Talk.Lines.Select(l => l.Text));
        Json(steps.Snapshot()).ShouldBe(Json(before.Snapshot()));
        again.Keeper.IsUnsaved(steps.Snapshot()).ShouldBeTrue();
    }

    // Else steps the AI wrote would run with the tester's own rights.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Steps_nobody_changed_are_still_VERAs(bool changed)
    {
        var before = await StepsAsync();
        before.Steps[0].Text = changed ? "click File" : before.Steps[0].Text;
        _app.KeepDraft();

        var (again, page) = await GoOnAgainAsync();
        await RunToEndAsync(again, ((StepsViewModel)page).RunCommand);

        var plan = _vera.Reopened!.Plans.ShouldHaveSingleItem();
        (plan.ProposedByVera, plan.LookAgain, plan.Sheet!.PassesWhen.Count, plan.Note).ShouldBe((!changed, false, 2, changed ? null : "First the way there."));
    }

    // Another version of VERA wrote it: the rules for VERA's own steps must not end because this one can't read a row.
    [Theory]
    [MemberData(nameof(RowChanges))]
    public async Task A_row_that_cant_be_read_is_no_change(bool isDraft, (string What, bool IsVERAs) change)
    {
        var test = _vera.Saved.Save(new SavedTest(isDraft ? "" : "Rectangle", "Word", Yesterday, Text)
        {
            Steps = ["click Insert", "dance wildly", "expect the rectangle"],
            ProposedByVera = true,
            Note = "First the way there.",
            IsDraft = isDraft,
        });
        (await SavedOpener.OpenAsync(_app, test)).ShouldBeNull();
        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        (steps.Snapshot().ProposedByVera, steps.Note).ShouldBe((true, "First the way there."));

        switch (change.What)
        {
            case "that row is deleted":
                await steps.Steps[1].DeleteCommand.RunAsync();
                break;
            case "another row is deleted":
                await steps.Steps[2].DeleteCommand.RunAsync();
                break;
            case "that row is changed":
                steps.Steps[1].Text = "dance slowly";
                break;
            case "another row is changed":
                steps.Steps[2].Text = "expect the circle";
                break;
            case "that row is deleted and back":
                await steps.Steps[1].DeleteCommand.RunAsync();
                await steps.UndoCommand.RunAsync();
                break;
        }

        steps.Snapshot().ProposedByVera.ShouldBe(change.IsVERAs);
    }

    [Fact]
    public async Task Steps_run_without_the_row_that_cant_be_read_are_the_testers()
    {
        var test = _vera.Saved.Save(new SavedTest("Rectangle", "Word", Yesterday, Text) { Steps = ["click Insert", "dance wildly", "expect the rectangle"], ProposedByVera = true });
        await SavedOpener.OpenAsync(_app, test);
        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        await steps.Steps[1].DeleteCommand.RunAsync();

        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        _vera.Session.Plans.ShouldHaveSingleItem().ProposedByVera.ShouldBeFalse();
        _app.Talk.Lines[0].Text.ShouldStartWith("I changed the steps.");
    }

    [Fact]
    public async Task Asked_words_go_along_after_opening()
    {
        AskBack();
        var write = await WritingAsync(Text);
        await write.MakeStepsCommand.RunAsync();
        write.Text = "the open one";
        _app.KeepDraft();

        var (again, page) = await GoOnAgainAsync();
        var opened = page.ShouldBeOfType<WriteTestViewModel>();
        opened.Text.ShouldBe("the open one");
        opened.Talk.Select(l => l.Text).ShouldBe([Text, "Which document?"]);
        await opened.MakeStepsCommand.RunAsync();

        // Its model never heard the first part.
        _vera.Reopened!.Asked.ShouldBe([Text + "\nthe open one"]);
        again.Page.ShouldBeOfType<StepsViewModel>().Name.ShouldBe(Text);
    }

    // The steps are what runs, and the answer is only on the text's page.
    [Fact]
    public async Task A_half_written_answer_comes_back_behind_the_steps()
    {
        await (await StepsAsync()).BackCommand.RunAsync();
        var write = (WriteTestViewModel)_app.Page!;
        AskBack();
        await write.MakeStepsCommand.RunAsync();
        write.Text = "the open";
        _app.KeepDraft();

        var (again, page) = await GoOnAgainAsync();

        var steps = page.ShouldBeOfType<StepsViewModel>();
        (steps.Name, steps.Steps.Count).ShouldBe((Text, 2));
        Json(steps.Snapshot()).ShouldBe(Json(write.Snapshot()!));
        await steps.BackCommand.RunAsync();
        var opened = again.Page.ShouldBeOfType<WriteTestViewModel>();
        (opened.Text, opened.HasStepsBefore).ShouldBe(("the open", true));
        opened.Snapshot()!.Asked.ShouldBe([Text]);
    }

    [Fact]
    public async Task Steps_that_look_again_are_written_again()
    {
        var before = await StepsAsync(more: true);
        before.Steps[0].Text = "click File";
        _app.KeepDraft();

        var (again, page) = await GoOnAgainAsync();

        var write = page.ShouldBeOfType<WriteTestViewModel>();
        (write.Text, write.Answer, write.ShowsAnswer, write.HasStepsBefore).ShouldBe((Text, WrittenAgain, true, false));

        // Kept until there are new ones: the tester wrote one of them.
        Json(write.Snapshot()!).ShouldBe(Json(before.Snapshot()));
        await write.MakeStepsCommand.RunAsync();
        again.Page.ShouldBeOfType<StepsViewModel>().Steps.Select(s => s.Text).ShouldBe(["click Insert", "expect the rectangle"]);
    }

    [Theory]
    [InlineData("a text")]
    [InlineData("steps")]
    [InlineData("steps that look again")]
    [InlineData("an answer")]
    public async Task A_saved_test_opens_with_nothing_unsaved(string what)
    {
        var test = new SavedTest("Rectangle", "Word", DateTimeOffset.Now.AddDays(-1), what == "an answer" ? "the open one" : Text)
        {
            Asked = what == "an answer" ? [Text] : [],
            Steps = what.StartsWith("steps", StringComparison.Ordinal) ? ["click File", "dance wildly"] : [],
            LookAgain = what == "steps that look again",
            Talk = [new TalkLine(false, Text, DateTimeOffset.Now)],
        };
        test = _vera.Saved.Save(test);

        (await SavedOpener.OpenAsync(_app, test)).ShouldBeNull();

        var page = _app.Page.ShouldBeAssignableTo<ISavablePage>()!;
        (page is StepsViewModel).ShouldBe(what == "steps");
        (_app.Keeper.SavedId, _app.Keeper.SavedName, _app.CanCloseNow).ShouldBe((test.Id, "Rectangle", true));
        Json(page.Snapshot()!).ShouldBe(Json(test));
        _app.KeepDraft();
        _vera.Saved.List().ShouldHaveSingleItem();

        // Changed, it is saved over without a question.
        if (page is StepsViewModel steps)
        {
            steps.Steps[0].Text = "click Insert";
        }
        else
        {
            ((WriteTestViewModel)page).Text = "Insert a circle";
        }

        await page.SaveCommand.RunAsync();
        _app.HasQuestion.ShouldBeFalse();
        _vera.Saved.List().ShouldHaveSingleItem().Id.ShouldBe(test.Id);
    }

    // Else the version from before the question shows, and counts as saved.
    [Fact]
    public async Task A_test_saved_in_the_question_opens_as_it_is_now()
    {
        var before = await SavedAsync("Rectangle");
        ((WriteTestViewModel)_app.Page!).Text = Text + " in red";

        var opening = SavedOpener.OpenAsync(_app, before);
        _app.Question.ShouldNotBeNull().Close(Reply.Yes);
        (await opening).ShouldBeNull();

        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe(Text + " in red");
        (_app.CanCloseNow, _app.Keeper.SavedId).ShouldBe((true, before.Id));
        _vera.Saved.List().ShouldHaveSingleItem().What.ShouldBe(Text + " in red");
    }

    // Nobody knows what is in it now, so the version from before must not count as saved.
    [Fact]
    public async Task A_saved_test_that_cant_be_read_right_now_isnt_opened()
    {
        var test = _vera.Saved.Save(new SavedTest("Rectangle", "Word", Yesterday, Text));
        await _app.StartAsync();
        var home = _app.Page;
        using var held = new FileStream(PathOf(test), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        (await SavedOpener.OpenAsync(_app, test)).ShouldBe("That test can't be read right now. Try again in a moment.");

        (_app.Page, _vera.Opened).ShouldBe((home, 0));
    }

    [Fact]
    public async Task A_draft_of_a_saved_test_saves_over_it()
    {
        var saved = await SavedAsync("Rectangle");
        ((WriteTestViewModel)_app.Page!).Text = Text + " in red";
        _app.KeepDraft();

        var (again, page) = await GoOnAgainAsync();
        await ((WriteTestViewModel)page).SaveCommand.RunAsync();

        again.HasQuestion.ShouldBeFalse();
        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Id, now.Name, now.What, now.IsDraft).ShouldBe((saved.Id, "Rectangle", Text + " in red", false));
    }

    // The tester went on with the saved test instead, and found the draft later.
    [Fact]
    public async Task An_old_draft_never_goes_over_a_newer_saved_test()
    {
        var saved = await SavedAsync("Rectangle");
        ((WriteTestViewModel)_app.Page!).Text = Text + " in red";
        _app.KeepDraft();
        _vera.Saved.Save(saved with { What = "Insert a blue rectangle", When = DateTimeOffset.Now.AddMinutes(1) });

        var (again, page) = await GoOnAgainAsync();
        var saving = ((WriteTestViewModel)page).SaveCommand.RunAsync();
        again.Question.ShouldNotBeNull().Name.ShouldBe("Rectangle");
        again.Question.Close(Reply.Yes);
        await saving;

        _vera.Saved.List().Select(t => t.What).ShouldBe(["Insert a blue rectangle", Text + " in red"], ignoreOrder: true);
        _vera.Saved.Find(saved.Id)!.What.ShouldBe("Insert a blue rectangle");
    }

    [Fact]
    public async Task The_draft_goes_when_the_test_ran()
    {
        var steps = await StepsAsync();
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem();

        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        Drafts.ShouldBeEmpty();
        _app.KeepDraft();
        Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_draft_goes_when_it_is_saved()
    {
        var write = await WritingAsync(Text);
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem();

        var saving = write.SaveCommand.RunAsync();
        _app.Question!.Close(Reply.Yes);
        await saving;
        _app.KeepDraft();

        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeFalse();
    }

    [Fact]
    public async Task The_draft_goes_when_the_tester_doesnt_want_it()
    {
        var write = await WritingAsync(Text);
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem();

        var leaving = write.BackCommand.RunAsync();
        _app.Question!.Close(Reply.No);
        await leaving;
        _app.KeepDraft();

        Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_draft_goes_when_the_text_is_emptied()
    {
        var write = await WritingAsync(Text);
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem();

        write.Text = "";
        _app.KeepDraft();

        Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task During_the_run_the_draft_stays()
    {
        var ends = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, _) =>
        {
            await ends.Task;
            return FakeSession.Passed(plan);
        };
        await (await StepsAsync()).RunCommand.RunAsync();
        _app.Page.ShouldBeOfType<RunViewModel>();

        _app.KeepDraft();

        var draft = Drafts.ShouldHaveSingleItem();
        draft.Steps.ShouldBe(["click Insert", "expect the rectangle"]);
        draft.Talk![^1].Text.ShouldBe("Run the test.");
        ends.SetResult();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_run_that_couldnt_be_kept_keeps_its_draft_until_it_runs_again()
    {
        var steps = await StepsAsync();
        var past = Path.Combine(_vera.FolderPath, "tests");
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(past, "", TestContext.Current.CancellationToken);

        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem().Steps.Count.ShouldBe(2);

        File.Delete(past);
        await ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel && _vera.Past.List().Count == 1);
        await FlowTests.Until(() => Drafts.Count == 0);
    }

    // The disk is full: the draft is the only place where these steps are.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Going_on_with_a_run_that_couldnt_be_kept_goes_on_in_its_draft(bool isUnfinished)
    {
        if (isUnfinished)
        {
            // Only the session that ran it knows how it goes on, and that one is gone with the app.
            _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Unfinished = true });
        }

        var (result, draft) = await NotKeptAsync();
        if (isUnfinished)
        {
            _vera.Running[0] = FakeVera.Word with { ProcessId = 99 };
        }

        await (isUnfinished ? result.RunAgainCommand : result.ChangeStepsCommand).RunAsync();

        var page = _app.Page.ShouldBeAssignableTo<ISavablePage>()!;
        (page is StepsViewModel).ShouldBe(!isUnfinished);
        (_app.Keeper.IsUnsaved(page.Snapshot()), _app.CanCloseNow).ShouldBe((true, false));
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem().Id.ShouldBe(draft.Id);
    }

    [Fact]
    public async Task Change_the_steps_of_a_run_the_tester_saved_leaves_nothing_unsaved()
    {
        var (result, _) = await NotKeptAsync();
        var saving = result.SaveCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Close(Reply.Yes);
        await saving;

        await result.ChangeStepsCommand.RunAsync();

        _app.Page.ShouldBeOfType<StepsViewModel>();
        _app.CanCloseNow.ShouldBeTrue();
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(WaysOn))]
    public async Task A_run_that_couldnt_be_kept_is_offered_once_it_is_left(string way)
    {
        var (result, draft) = await NotKeptAsync();

        await GoOnToAsync(result, way);
        _app.KeepDraft();
        _app.HasQuestion.ShouldBeFalse();
        Drafts.ShouldHaveSingleItem().Id.ShouldBe(draft.Id);

        // Nobody is writing it any more.
        using (var other = new SavedTests(SavedFolder))
        {
            other.IsTakenElsewhere(draft.Id!).ShouldBeFalse();
        }

        await _app.HomeCommand.RunAsync();
        var home = _app.Page.ShouldBeOfType<HomeViewModel>();
        home.GoOnText.ShouldBe("Go on with “Insert a rectangle”");
        await home.GoOnCommand.RunAsync();
        _app.Page.ShouldBeOfType<StepsViewModel>().Steps.Select(s => s.Text).ShouldBe(["click Insert", "expect the rectangle"]);
        _app.CanCloseNow.ShouldBeFalse();
    }

    [Theory]
    [MemberData(nameof(WaysOn))]
    public async Task A_run_that_was_saved_leaves_no_draft(string way)
    {
        var (result, _) = await NotKeptAsync();
        var saving = result.SaveCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Close(Reply.Yes);
        await saving;

        await GoOnToAsync(result, way);
        _app.KeepDraft();

        _app.HasQuestion.ShouldBeFalse();
        Drafts.ShouldBeEmpty();
    }

    // The draft couldn't be written either, and now there is room again.
    [Fact]
    public async Task A_run_that_couldnt_be_kept_gets_a_draft_when_it_has_none()
    {
        var (result, draft) = await NotKeptAsync();
        File.Delete(PathOf(draft));

        _app.KeepDraft();
        await result.NewTestCommand.RunAsync();

        var kept = Drafts.ShouldHaveSingleItem();
        (kept.What, kept.Steps.Count).ShouldBe((Text, 2));
    }

    // A virus scanner can hold its file for a moment.
    [Fact]
    public async Task A_draft_nobody_wants_goes_on_the_list_of_apps_too()
    {
        var write = await WritingAsync(Text);
        _app.KeepDraft();
        using (Holding.Of(SavedFolder, Drafts.ShouldHaveSingleItem().Id!))
        {
            var leaving = write.BackCommand.RunAsync();
            _app.Question!.Close(Reply.No);
            await leaving;
            _app.Page.ShouldBeOfType<PickAppViewModel>();
            Drafts.ShouldHaveSingleItem();
        }

        // The window calls it every second, and when it closes.
        _app.CanCloseNow.ShouldBeTrue();
        _app.KeepDraft();

        Drafts.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_new_test_leaves_an_old_draft_alone()
    {
        var old = Keep("Insert a circle", daysAgo: 1);
        var before = await File.ReadAllTextAsync(PathOf(old), TestContext.Current.CancellationToken);

        await _app.StartAsync();
        await WritingAsync(Text);
        _app.KeepDraft();
        Drafts.Select(t => t.What).ShouldBe([Text, "Insert a circle"]);

        var leaving = _app.NewTestAsync();
        _app.Question!.Close(Reply.No);
        await leaving;

        Drafts.ShouldHaveSingleItem().Id.ShouldBe(old.Id);
        (await File.ReadAllTextAsync(PathOf(old), TestContext.Current.CancellationToken)).ShouldBe(before);
    }

    [Fact]
    public async Task The_app_must_be_open()
    {
        Keep(Text, daysAgo: 1);
        _vera.Running.Clear();
        await _app.StartAsync();
        var home = (HomeViewModel)_app.Page!;
        var told = new List<string?>();
        home.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        await home.GoOnCommand.RunAsync();

        home.Notice.ShouldBe("Word isn't open. Open Word first, then try again.");
        told.ShouldBe([nameof(home.Notice)]);
        (_app.Page == home, _vera.Opened, Drafts.Count).ShouldBe((true, 0, 1));

        _vera.Running.Add(FakeVera.Word);
        await home.GoOnCommand.RunAsync();
        home.Notice.ShouldBeNull();
        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe(Text);
    }

    [Fact]
    public async Task Restarted_app_is_found_by_its_name()
    {
        Keep(Text, daysAgo: 1);
        var restarted = FakeVera.Word with { ProcessId = 99, WindowTitle = "Document2" };
        _vera.Running[0] = restarted;
        await _app.StartAsync();

        await ((HomeViewModel)_app.Page!).GoOnCommand.RunAsync();

        _vera.LastOpened.ShouldBe(restarted);
        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(restarted);
    }

    [Theory]
    [InlineData(Reply.Stay)]
    [InlineData(Reply.No)]
    [InlineData(Reply.Yes)]
    public async Task Another_test_being_made_is_asked_about_first(Reply reply)
    {
        var old = Keep("Insert a circle", daysAgo: 1);
        var write = await WritingAsync(Text);
        await _app.HomeCommand.RunAsync();
        var home = (HomeViewModel)_app.Page!;

        var going = home.GoOnCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Text.ShouldBe("Save this test before you leave it?");
        _app.Question.Close(reply);
        await going;

        home.Notice.ShouldBeNull();
        Drafts.Select(t => t.Id).ShouldContain(old.Id);
        if (reply == Reply.Stay)
        {
            _app.Page.ShouldBeSameAs(home);
            await _app.TestCommand.RunAsync();
            _app.Page.ShouldBeSameAs(write);
            _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
            return;
        }

        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe("Insert a circle");
        _vera.Saved.List().Select(t => (t.What, t.IsDraft)).ShouldBe(reply == Reply.Yes ? [(Text, false), ("Insert a circle", true)] : [("Insert a circle", true)], ignoreOrder: true);
    }

    [Fact]
    public async Task A_disk_that_cant_be_written_doesnt_stop_the_typing()
    {
        _vera.BlockSaving();
        var write = await WritingAsync(Text);

        _app.KeepDraft();
        write.Text += " in red";
        _app.KeepDraft();
        await _app.HomeCommand.RunAsync();
        ((HomeViewModel)_app.Page!).GoOnText.ShouldBeNull();

        (write.Text, write.SaveProblem, write.Error).ShouldBe((Text + " in red", null, null));

        // As soon as there is room again, it is kept.
        File.Delete(SavedFolder);
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem().What.ShouldBe(Text + " in red");
    }

    [Fact]
    public Task The_window_keeps_the_draft_every_second() => Ui.RunAsync(async () =>
    {
        var window = new MainWindow(_app, _ => null);
        await _app.StartAsync();
        window.Show();
        try
        {
            var write = await WritingAsync(Text);
            await FlowTests.Until(() => Drafts.Count == 1);

            write.Text += " in red";
            await FlowTests.Until(() => Drafts is [{ What: Text + " in red" }]);
        }
        finally
        {
            Ui.Close(window);
            Dispatcher.UIThread.RunJobs();
        }
    });

    // It would hide the draft of a VERA that crashed.
    [Fact]
    public async Task A_draft_another_window_is_writing_isnt_offered()
    {
        await WritingAsync(Text);
        _app.KeepDraft();
        using var otherVera = new FakeVera(_vera.FolderPath);
        var other = otherVera.NewApp();
        await other.StartAsync();
        other.Page.ShouldBeOfType<HomeViewModel>().GoOnText.ShouldBeNull();

        Keep("Insert a circle", daysAgo: 1);
        await other.SettingsCommand.RunAsync();
        await other.HomeCommand.RunAsync();

        other.Page.ShouldBeOfType<HomeViewModel>().GoOnText.ShouldBe("Go on with “Insert a circle”");
        Drafts[0].What.ShouldBe(Text);
        using var third = new SavedTests(SavedFolder);
        third.Take(Drafts[0].Id!).ShouldBeFalse();
    }

    // Its window goes on writing it, so this one must not delete it, or write over it.
    [Fact]
    public async Task A_draft_another_window_took_meanwhile_is_opened_as_a_copy()
    {
        var theirs = Keep(Text, daysAgo: 1);
        using var otherVera = new FakeVera(_vera.FolderPath);
        var (mine, copy, other) = await OpenTwiceAsync(otherVera);

        ((WriteTestViewModel)copy).Text += " in red";
        other.KeepDraft();
        Drafts.Select(t => t.What).ShouldBe([Text + " in red", Text]);

        var leaving = ((WriteTestViewModel)copy).BackCommand.RunAsync();
        other.Question!.Close(Reply.No);
        await leaving;
        var left = Drafts.ShouldHaveSingleItem();
        (left.Id, left.What).ShouldBe((theirs.Id, Text));

        // The first window still writes in it.
        ((WriteTestViewModel)mine).Text = "Insert a circle";
        _app.KeepDraft();
        Drafts.ShouldHaveSingleItem().Id.ShouldBe(theirs.Id);
    }

    [Theory]
    [InlineData("Save", false)]
    [InlineData("Save", true)]
    [InlineData("Back", false)]
    [InlineData("Back", true)]
    public async Task A_copy_never_goes_over_what_the_other_window_saved(string way, bool isKeptFirst)
    {
        var saved = KeepDraftOfSaved();
        using var otherVera = new FakeVera(_vera.FolderPath);
        var (mine, page, other) = await OpenTwiceAsync(otherVera);
        ((WriteTestViewModel)mine).Text = "Insert a blue rectangle";
        await ((WriteTestViewModel)mine).SaveCommand.RunAsync();
        _app.HasQuestion.ShouldBeFalse();

        var copy = (WriteTestViewModel)page;
        copy.Text = "Insert a green rectangle";
        if (isKeptFirst)
        {
            // Opened after a crash it must not go over it either.
            other.KeepDraft();
            Drafts.ShouldHaveSingleItem().DraftOf.ShouldBeNull();
        }

        var saving = (way == "Save" ? copy.SaveCommand : copy.BackCommand).RunAsync();
        other.Question.ShouldNotBeNull().Name.ShouldBe("Rectangle");
        other.Question.Close(Reply.Yes);
        await FlowTests.Until(() => saving.IsCompleted);

        _vera.Saved.List().Select(t => (t.Name, t.What)).ShouldBe([("Rectangle", "Insert a green rectangle"), ("Rectangle", "Insert a blue rectangle")]);
        _vera.Saved.Find(saved.Id)!.What.ShouldBe("Insert a blue rectangle");
    }

    [Fact]
    public async Task A_copy_saves_over_the_test_while_nobody_else_did()
    {
        var saved = KeepDraftOfSaved();
        using var otherVera = new FakeVera(_vera.FolderPath);
        var (mine, page, other) = await OpenTwiceAsync(otherVera);
        var copy = (WriteTestViewModel)page;

        // Its own save is no change by somebody else.
        foreach (var text in new[] { "Insert a green rectangle", "Insert a red rectangle" })
        {
            copy.Text = text;
            var over = copy.SaveCommand.RunAsync();
            other.HasQuestion.ShouldBeFalse();
            await over;
            copy.SavedNote.ShouldBe("Saved.");
            _vera.Saved.List().Single(t => !t.IsDraft).ShouldSatisfyAllConditions(t => t.Id.ShouldBe(saved.Id), t => t.What.ShouldBe(text));
        }

        // But the other window can still save its own.
        ((WriteTestViewModel)mine).Text = "Insert a blue rectangle";
        await ((WriteTestViewModel)mine).SaveCommand.RunAsync();
        copy.Text = "Insert a line";
        var saving = copy.SaveCommand.RunAsync();
        other.Question.ShouldNotBeNull().Close(Reply.No);
        await saving;
        _vera.Saved.Find(saved.Id)!.What.ShouldBe("Insert a blue rectangle");
    }

    // The run of a copy, and the steps opened from it, are still of the copy.
    [Theory]
    [InlineData("before the run")]
    [InlineData("before the result")]
    [InlineData("after the run")]
    public async Task A_copy_that_ran_never_goes_over_what_the_other_window_saved(string when)
    {
        var saved = KeepDraftOfSaved("click Insert", "expect the rectangle");
        using var otherVera = new FakeVera(_vera.FolderPath);
        var (mine, page, other) = await OpenTwiceAsync(otherVera);
        async Task TheySaveAsync()
        {
            ((StepsViewModel)mine).Steps[0].Text = "click Shapes";
            await ((StepsViewModel)mine).SaveCommand.RunAsync();
        }

        if (when == "before the run")
        {
            await TheySaveAsync();
        }

        await ((StepsViewModel)page).RunCommand.RunAsync();
        await FlowTests.Until(() => other.Page is ResultViewModel);
        if (when == "before the result")
        {
            await TheySaveAsync();
        }

        await ((ResultViewModel)other.Page!).ChangeStepsCommand.RunAsync();
        if (when == "after the run")
        {
            await TheySaveAsync();
        }

        var steps = other.Page.ShouldBeOfType<StepsViewModel>();
        steps.Steps[0].Text = "click File";
        var saving = steps.SaveCommand.RunAsync();
        other.Question.ShouldNotBeNull().Close(Reply.Yes);
        await saving;

        _vera.Saved.Find(saved.Id)!.Steps[0].ShouldBe("click Shapes");
        _vera.Saved.List().Where(t => !t.IsDraft).Select(t => t.Steps[0]).ShouldBe(["click File", "click Shapes"]);
    }

    // Saved, run or deleted by another window: here it can't be told which.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_draft_that_is_gone_meanwhile_doesnt_come_back(bool isOpen)
    {
        Keep("Insert a circle", daysAgo: 2);
        var gone = Keep(Text, daysAgo: 1);
        await _app.StartAsync();
        var home = (HomeViewModel)_app.Page!;
        var told = new List<string?>();
        home.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        _vera.Saved.Delete(gone.Id!);
        if (!isOpen)
        {
            _vera.Running.Clear();
        }

        await home.GoOnCommand.RunAsync();

        (home.Notice, home.GoOnText, _app.Page == home, _vera.Opened).ShouldBe((Gone, "Go on with “Insert a circle”", true, 0));
        told.ShouldBe([nameof(home.Notice), nameof(home.GoOnText)], ignoreOrder: true);
        Drafts.ShouldHaveSingleItem().What.ShouldBe("Insert a circle");

        // The last one.
        _vera.Saved.Delete(Drafts[0].Id!);
        await home.GoOnCommand.RunAsync();
        (home.Notice, home.GoOnText, home.GoOnCommand.CanExecute()).ShouldBe((Gone, null, false));
    }

    [Fact]
    public async Task A_draft_that_is_gone_under_the_question_doesnt_come_back()
    {
        var gone = Keep("Insert a circle", daysAgo: 1);
        var write = await WritingAsync(Text);
        await _app.HomeCommand.RunAsync();
        var home = (HomeViewModel)_app.Page!;

        var going = home.GoOnCommand.RunAsync();
        _vera.Saved.Delete(gone.Id!);
        _app.Question.ShouldNotBeNull().Close(Reply.No);
        await going;

        (home.Notice, home.GoOnText, _app.Page == home).ShouldBe((Gone, null, true));

        // Nothing took the place of the test being made, so it is still there.
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(write);
        _app.CanCloseNow.ShouldBeFalse();
        Drafts.ShouldHaveSingleItem().What.ShouldBe(Text);
    }

    // VERA still writes files while a test runs, so the folder must not go before it is over.
    private static async Task RunToEndAsync(AppViewModel app, Command run)
    {
        RunViewModel? running = null;
        app.PropertyChanged += (_, _) => running = app.Page as RunViewModel ?? running;
        await run.RunAsync();
        await running.ShouldNotBeNull().Ended.WaitAsync(TestContext.Current.CancellationToken);
        app.Page.ShouldBeOfType<ResultViewModel>();
    }

    private async Task<WriteTestViewModel> WritingAsync(string text)
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = text;
        return write;
    }

    /// <summary>VERA's steps, with two conditions and why the first steps are there.</summary>
    private async Task<StepsViewModel> StepsAsync(bool more = false)
    {
        var sheet = new TaskSheet("A rectangle is inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"]), new PassCondition("It is red", [])], []);
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle")) { Sheet = sheet, Note = "First the way there.", More = more });
        await (await WritingAsync(Text)).MakeStepsCommand.RunAsync();
        return _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    private async Task<SavedTest> SavedAsync(string name)
    {
        var saving = (await WritingAsync(Text)).SaveCommand.RunAsync();
        _app.Question!.Name = name;
        _app.Question.Close(Reply.Yes);
        await saving;
        return _vera.Saved.List().ShouldHaveSingleItem();
    }

    private void AskBack() => _vera.Session.Write = (_, _) =>
        Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") });

    /// <summary>A draft from yesterday that ran and couldn't be written to the past tests. They can be written again now.</summary>
    private async Task<(ResultViewModel Result, SavedTest Draft)> NotKeptAsync()
    {
        var draft = _vera.Saved.Save(new SavedTest("", "Word", Yesterday, Text) { Steps = ["click Insert", "expect the rectangle"], IsDraft = true });
        await _app.StartAsync();
        await ((HomeViewModel)_app.Page!).GoOnCommand.RunAsync();
        var past = Path.Combine(_vera.FolderPath, "tests");
        await File.WriteAllTextAsync(past, "", TestContext.Current.CancellationToken);
        await _app.Page.ShouldBeOfType<StepsViewModel>().RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        File.Delete(past);
        Drafts.ShouldHaveSingleItem().Id.ShouldBe(draft.Id);
        return ((ResultViewModel)_app.Page!, draft);
    }

    private async Task GoOnToAsync(ResultViewModel result, string way)
    {
        switch (way)
        {
            case "Test something else":
                await result.NewTestCommand.RunAsync();
                break;
            case "another app":
                await _app.OpenFromIconAsync(_vera.Running[1]);
                _app.Page.ShouldBeOfType<WriteTestViewModel>();
                break;
            case "the menu":
                await _app.TestCommand.RunAsync();
                _app.Page.ShouldBeOfType<PickAppViewModel>();
                break;
            case "the front page":
                await _app.HomeCommand.RunAsync();
                await ((HomeViewModel)_app.Page!).StartCommand.RunAsync();
                _app.Page.ShouldBeOfType<PickAppViewModel>();
                break;
            case "a saved test":
                (await SavedOpener.OpenAsync(_app, _vera.Saved.Save(new SavedTest("Circle", "Word", Yesterday, "Insert a circle")))).ShouldBeNull();
                break;
            case "a past test":
                var past = _vera.Past.Save(new PastTest("Insert a circle", "Word", DateTimeOffset.Now, "Passed", [new PastStep("click Shapes", "Done", null, null)], true));
                (await PastTestsViewModel.RunAgainAsync(_app, past)).ShouldBeNull();
                break;
        }
    }

    /// <summary>A saved test from two days ago, and a draft that changes it.</summary>
    private SavedTest KeepDraftOfSaved(params string[] steps)
    {
        var saved = _vera.Saved.Save(new SavedTest("Rectangle", "Word", Yesterday.AddDays(-1), Text) { Steps = steps });
        _vera.Saved.Save(new SavedTest("", "Word", Yesterday, Text + " in red") { Steps = steps, IsDraft = true, DraftOf = saved.Id });
        return saved;
    }

    /// <summary>Two windows offer the same draft, and it is pressed in both: the second one gets a copy.</summary>
    private async Task<(object Mine, object Copy, AppViewModel Other)> OpenTwiceAsync(FakeVera otherVera)
    {
        var other = otherVera.NewApp();
        await other.StartAsync();
        await _app.StartAsync();
        await ((HomeViewModel)_app.Page!).GoOnCommand.RunAsync();
        await ((HomeViewModel)other.Page!).GoOnCommand.RunAsync();
        other.CanCloseNow.ShouldBeFalse();
        return (_app.Page!, other.Page!, other);
    }

    /// <summary>A draft from an earlier start.</summary>
    private SavedTest Keep(string what, int daysAgo) => _vera.Saved.Save(new SavedTest("", "Word", DateTimeOffset.Now.AddDays(-daysAgo), what) { IsDraft = true });

    private string PathOf(SavedTest test) => Path.Combine(SavedFolder, test.Id + ".json");

    /// <summary>VERA was closed without a question, and is opened again.</summary>
    private async Task<AppViewModel> StartAgainAsync()
    {
        _vera.NewSessions = true;
        var app = _vera.NewApp();
        await app.StartAsync();
        return app;
    }

    private async Task<(AppViewModel App, object Page)> GoOnAgainAsync()
    {
        var app = await StartAgainAsync();
        await app.Page.ShouldBeOfType<HomeViewModel>().GoOnCommand.RunAsync();
        return (app, app.Page!);
    }

    // Only the test itself: a file has a name, a time and an Id as well.
    private static string Json(SavedTest test) => JsonSerializer.Serialize(test with { Name = "", When = default, Id = null, IsDraft = false, DraftOf = null });
}
