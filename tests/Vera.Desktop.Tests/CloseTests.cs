using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

using Vera.Application;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>VERA closes only after the tester said what to do with a test that isn't saved, or that runs.</summary>
[Collection(Ui.Collection)]
public sealed class CloseTests : IDisposable
{
    private const string Text = "Insert a rectangle";
    private const string Unsaved = "Save this test before VERA closes?";
    private const string Running = "A test is running. Stop it and close VERA?";

    private static readonly TestPlan Plan = new(FakeSession.Steps("click Insert"), LookAgain: false, ProposedByVera: true);

    private readonly FakeVera _vera = new();
    private readonly FloatingScreen _screen = new(null!);

    // Ends the test that runs; Stop does that too.
    private readonly TaskCompletionSource _ends = new();
    private bool _isClosed;

    public void Dispose() => _vera.Dispose();

    [Theory]
    [InlineData("the front page")]
    [InlineData("an empty text")]
    [InlineData("a saved test")]
    [InlineData("a test that ran")]
    [InlineData("a question about something else")]
    public Task Closing_with_nothing_to_lose_just_closes(string what) => WithVera(async (app, window) =>
    {
        switch (what)
        {
            case "an empty text":
                await WritingAsync(app, "  ");
                break;
            case "a saved test":
                await SavedAsync(app);
                break;
            case "a test that ran":
                await WritingAsync(app, Text);
                await FlowTests.RunToEndAsync(app, () => app.RunTest(_vera.Session, Text, Plan));
                break;
            case "a question about something else":
                _ = app.AskAsync("Delete all past tests?", ct: TestContext.Current.CancellationToken);
                break;
        }

        app.CanCloseNow.ShouldBeTrue();
        window.Close();

        _isClosed.ShouldBeTrue();
        app.Question?.Text.ShouldBe("Delete all past tests?");
    });

    [Fact]
    public Task Closing_asks_and_stays_when_the_tester_stays() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        app.Keeper.KeepDraft(write.Snapshot());

        app.CanCloseNow.ShouldBeFalse();
        window.Close();
        var question = app.Question.ShouldNotBeNull();
        (question.Yes, question.No, question.Stay, question.Name).ShouldBe(("Save", "Don't save", "Stay here", Text));
        await AnswerAsync(app, Unsaved, Reply.Stay);

        ShouldBeOpen(window);
        app.Page.ShouldBeSameAs(write);
        write.Text.ShouldBe(Text);
        app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeTrue();

        // The next time it asks again.
        window.Close();
        await AnswerAsync(app, Unsaved, Reply.No);
        await UntilClosedAsync();
    });

    // Also from another page, where the test isn't on the screen.
    [Fact]
    public Task Closing_saves_and_closes() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        app.Keeper.KeepDraft(write.Snapshot());
        await app.SettingsCommand.RunAsync();

        window.Close();
        app.Question!.Name = "Rectangle";
        await AnswerAsync(app, $"“{Text}” isn't saved. Save it before VERA closes?", Reply.Yes);
        await UntilClosedAsync();

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.Name, saved.What, saved.IsDraft).ShouldBe(("Rectangle", Text, false));
    });

    [Theory]
    [InlineData(Text, 1)]
    [InlineData("With a wrong password", 2)]
    public Task Closing_never_saves_over_a_test_under_another_name(string name, int saved) => WithVera(async (app, window) =>
    {
        await SavedAsync(app);
        var id = app.Keeper.SavedId;
        ((WriteTestViewModel)app.Page!).Text += " in red";

        window.Close();
        app.Question!.Name = name;
        await AnswerAsync(app, Unsaved, Reply.Yes);
        await UntilClosedAsync();

        _vera.Saved.List().Count.ShouldBe(saved);
        (_vera.Saved.Find(id)!.Name, _vera.Saved.Find(id)!.What).ShouldBe((Text, saved == 1 ? Text + " in red" : Text));
    });

    [Fact]
    public Task Dont_save_closes_and_leaves_no_draft() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        app.Keeper.KeepDraft(write.Snapshot());

        window.Close();
        await AnswerAsync(app, Unsaved, Reply.No);
        await UntilClosedAsync();

        _vera.Saved.List().ShouldBeEmpty();
    });

    [Fact]
    public Task When_saving_fails_VERA_stays_and_says_why() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "saved"), "", TestContext.Current.CancellationToken);

        window.Close();
        await AnswerAsync(app, Unsaved, Reply.Yes);
        await FlowTests.Until(() => write.SaveProblem is not null);

        ShouldBeOpen(window);
        app.Page.ShouldBeSameAs(write);
        app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
    });

    [Fact]
    public Task Closing_twice_asks_once() => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        var asked = QuestionsFromNow(app);

        window.Close();
        window.Close();
        await AnswerAsync(app, Unsaved, Reply.Stay);
        Dispatcher.UIThread.RunJobs();

        asked.ShouldBe([Unsaved]);
        ShouldBeOpen(window);
    });

    [Theory]
    [InlineData("hidden")]
    [InlineData("minimized")]
    [InlineData("small and minimized")]
    public Task Quit_from_the_icon_shows_the_window_with_the_question(string how) => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        if (how != "minimized")
        {
            await window.ToggleFromIconAsync();
        }

        await PutAwayAsync();
        IconTests.Choose(window, "Quit VERA");

        ShouldBeOpen(window);
        window.Topmost.ShouldBe(how != "minimized");
        app.Question.ShouldNotBeNull().Text.ShouldBe(Unsaved);

        // Put away with the question on it, it comes back with the same one.
        await PutAwayAsync();
        IconTests.Choose(window, "Quit VERA");
        ShouldBeOpen(window);
        await AnswerAsync(app, Unsaved, Reply.No);
        await UntilClosedAsync();

        async Task PutAwayAsync()
        {
            if (how == "hidden")
            {
                await window.ToggleFromIconAsync();
                window.IsVisible.ShouldBeFalse();
            }
            else
            {
                window.WindowState = WindowState.Minimized;
            }
        }
    });

    // The tester sees the question in the window over the app; VERA's own is hidden meanwhile.
    [Fact]
    public Task Closing_during_a_run_asks_and_stops_it() => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        Run(app);
        var kept = 0;
        window.Closed += (_, _) => kept = _vera.Past.List().Count;

        app.CanCloseNow.ShouldBeFalse();
        window.Close();
        var question = app.Question.ShouldNotBeNull();
        (question.Yes, question.No, question.HasStay, question.HasName).ShouldBe(("Stop and close", "Keep going", false, false));
        ShouldRunOn(app, window);
        await AnswerAsync(app, Running, Reply.Yes);
        await UntilClosedAsync();

        kept.ShouldBe(1);
        _vera.Past.List().ShouldHaveSingleItem().StoppedByTester.ShouldBeTrue();
        app.Talk.Lines.Count(l => l.Text == "Stop.").ShouldBe(1);
        (_screen.Window, window.IconShown).ShouldBe((null, null));
    });

    // Else the run is lost and nobody reads why.
    [Fact]
    public Task A_run_that_couldnt_be_kept_keeps_VERA_open() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        app.Keeper.KeepDraft(write.Snapshot());
        await File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "tests"), "", TestContext.Current.CancellationToken);
        Run(app);

        await FlowTests.RunToEndAsync(app, async () =>
        {
            window.Close();
            await AnswerAsync(app, Running, Reply.Yes);
        });
        Dispatcher.UIThread.RunJobs();

        ShouldBeOpen(window);
        app.Page.ShouldBeOfType<ResultViewModel>().Notice.ShouldNotBeNull().ShouldContain("couldn't be saved");

        window.Close();
        app.HasQuestion.ShouldBeFalse();
        _isClosed.ShouldBeTrue();
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeTrue();
    });

    [Fact]
    public Task Keep_going_keeps_the_run_and_the_window() => WithVera(async (app, window) =>
    {
        Run(app);

        window.Close();
        await AnswerAsync(app, Running, Reply.No);
        ShouldRunOn(app, window);

        await FlowTests.RunToEndAsync(app, () => _ends.SetResult());
        ShouldBeOpen(window);
        _vera.Past.List().ShouldHaveSingleItem().StoppedByTester.ShouldBeFalse();
    });

    // Nobody said that VERA should close, and the result is new.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_question_goes_away_when_the_test_ends_first(bool byEsc) => WithVera(async (app, window) =>
    {
        Run(app);
        window.Close();
        app.HasQuestion.ShouldBeTrue();

        await FlowTests.RunToEndAsync(app, () =>
        {
            if (byEsc)
            {
                _vera.Esc!();
            }
            else
            {
                _ends.SetResult();
            }
        });
        await FlowTests.Until(() => !app.HasQuestion);
        Dispatcher.UIThread.RunJobs();
        ShouldBeOpen(window);
        window.Close();
        _isClosed.ShouldBeTrue();
    });

    [Fact]
    public Task A_test_that_is_stopping_already_isnt_asked_about() => WithVera(async (app, window) =>
    {
        _vera.Session.Run = (_, _, _) => UntilEndAsync();
        app.RunTest(_vera.Session, Text, Plan);
        ((RunViewModel)app.Page!).Stop();

        window.Close();

        app.HasQuestion.ShouldBeFalse();
        _isClosed.ShouldBeFalse();
        _ends.SetResult();
        await UntilClosedAsync();
        _vera.Past.List().ShouldHaveSingleItem();
    });

    // Esc, or the test itself: it stops while the question waits for its turn.
    [Fact]
    public Task A_test_that_stops_before_its_question_comes_isnt_asked_about() => WithVera(async (app, window) =>
    {
        var other = app.AskAsync("Go ahead?", ct: TestContext.Current.CancellationToken);
        _vera.Session.Run = (_, _, _) => UntilEndAsync();
        app.RunTest(_vera.Session, Text, Plan);
        var asked = QuestionsFromNow(app);
        window.Close();
        ((RunViewModel)app.Page!).Stop();

        app.Question!.Close(Reply.Yes);
        await other;
        Dispatcher.UIThread.RunJobs();

        asked.ShouldBeEmpty();
        _isClosed.ShouldBeFalse();
        _ends.SetResult();
        await UntilClosedAsync();
        _vera.Past.List().ShouldHaveSingleItem();
    });

    [Fact]
    public Task A_test_that_started_and_stopped_under_the_question_is_waited_for() => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        window.Close();
        _vera.Session.Run = (_, _, _) => UntilEndAsync();
        app.RunTest(_vera.Session, Text, Plan);
        ((RunViewModel)app.Page!).Stop();

        await AnswerAsync(app, Unsaved, Reply.No);
        Dispatcher.UIThread.RunJobs();

        _isClosed.ShouldBeFalse();
        _ends.SetResult();
        await UntilClosedAsync();
        _vera.Past.List().ShouldHaveSingleItem();
    });

    // Behind another window the question, and so VERA, seem to do nothing.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Quit_from_the_icon_brings_the_window_forward(bool isAskingAlready) => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        if (isAskingAlready)
        {
            _ = app.AskAsync("Go ahead?", ct: TestContext.Current.CancellationToken);
        }
        else
        {
            IconTests.Choose(window, "Quit VERA");
        }

        Dispatcher.UIThread.RunJobs();
        var forward = 0;
        window.Activated += (_, _) => forward++;
        var asked = QuestionsFromNow(app);

        IconTests.Choose(window, "Quit VERA");
        Dispatcher.UIThread.RunJobs();

        forward.ShouldBeGreaterThan(0);
        asked.ShouldBeEmpty();
    });

    // It isn't in the past tests then, so its steps are still asked about.
    [Fact]
    public Task A_test_that_doesnt_end_doesnt_keep_VERA_open() => WithVera(async (app, window) =>
    {
        app.TimeToStop = TimeSpan.FromMilliseconds(20);
        app.Show(new StepsViewModel(app, _vera.Session, Text, Plan));
        _vera.Session.Run = (_, _, _) => UntilEndAsync();
        app.RunTest(_vera.Session, Text, Plan);

        window.Close();
        await AnswerAsync(app, Running, Reply.Yes);
        await FlowTests.Until(() => app.HasQuestion);
        await AnswerAsync(app, Unsaved, Reply.No);

        await UntilClosedAsync();
    });

    // It took longer than VERA waits, and the tester said what to do with it.
    [Theory]
    [InlineData(Reply.No, true)]
    [InlineData(Reply.No, false)]
    [InlineData(Reply.Yes, true)]
    [InlineData(Reply.Yes, false)]
    public Task A_run_that_ends_while_VERA_asks_leaves_no_draft(Reply reply, bool canBeKept) => WithVera(async (app, window) =>
    {
        app.TimeToStop = TimeSpan.FromMilliseconds(20);
        app.Show(new StepsViewModel(app, _vera.Session, Text, Plan));
        app.Keeper.IsUnsaved(((StepsViewModel)app.Page!).Snapshot()).ShouldBeTrue();
        _vera.Session.Run = (_, _, _) => UntilEndAsync();
        app.RunTest(_vera.Session, Text, Plan);
        if (!canBeKept)
        {
            await File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "tests"), "", TestContext.Current.CancellationToken);
        }

        window.Close();
        await AnswerAsync(app, Running, Reply.Yes);
        await FlowTests.Until(() => app.Question?.Text == Unsaved);
        app.KeepDraft();
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeTrue();
        await FlowTests.RunToEndAsync(app, () => _ends.SetResult());
        await AnswerAsync(app, Unsaved, reply);
        await UntilClosedAsync();

        _vera.Past.List().Count.ShouldBe(canBeKept ? 1 : 0);
        _vera.Saved.List().Select(t => t.IsDraft).ShouldBe(reply == Reply.Yes ? [false] : []);
    });

    // "Don't save" was said before, about leaving a test that then went on. Now nobody asked, and the draft is all there is.
    [Fact]
    public Task An_old_Dont_save_says_nothing_about_a_run_that_couldnt_be_kept() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        await app.OpenFromIconAsync(_vera.Running[1]);
        _vera.Opening = () => throw new InvalidOperationException("Gone.");
        var leaving = app.TakeOfferCommand.RunAsync();
        await AnswerAsync(app, "Save this test before you leave it?", Reply.No);
        await Should.ThrowAsync<InvalidOperationException>(() => leaving);
        write.Text += " in red";
        app.TimeToStop = TimeSpan.FromMilliseconds(20);
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "tests"), "", TestContext.Current.CancellationToken);
        await FlowTests.RunToEndAsync(app, () => app.RunTest(_vera.Session, Text, Plan));

        // It runs once more and doesn't stop in time.
        _vera.Session.Run = (_, _, _) => UntilEndAsync();
        await ((ResultViewModel)app.Page!).RunAgainCommand.RunAsync();
        window.Close();
        await AnswerAsync(app, Running, Reply.Yes);
        await UntilClosedAsync();

        var draft = _vera.Saved.List().ShouldHaveSingleItem();
        (draft.What, draft.IsDraft).ShouldBe((Text + " in red", true));
    });

    // The app took a while to open again, and the test starts under the question.
    [Fact]
    public Task A_test_that_starts_meanwhile_is_asked_about_too() => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        window.Close();
        Run(app);

        await AnswerAsync(app, Unsaved, Reply.No);
        await FlowTests.Until(() => app.HasQuestion);
        await AnswerAsync(app, Running, Reply.No);
        ShouldRunOn(app, window);

        // "Don't save" was for closing, which didn't happen.
        await FlowTests.RunToEndAsync(app, () => app.Page.ShouldBeOfType<RunViewModel>().Stop());
        ShouldBeOpen(window);
    });

    // On Windows a sign-out comes as the end of the app. A restart of VERA on a Mac does too, and doesn't ask the window.
    [Theory]
    [InlineData(WindowCloseReason.OSShutdown, false, false)]
    [InlineData(WindowCloseReason.OSShutdown, false, true)]
    [InlineData(WindowCloseReason.ApplicationShutdown, false, false)]
    [InlineData(WindowCloseReason.ApplicationShutdown, true, false)]
    public Task When_the_computer_shuts_down_the_draft_is_kept_and_nothing_is_asked(WindowCloseReason reason, bool isForced, bool isAsking) => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        if (isAsking)
        {
            window.Close();
        }

        _vera.Saved.List().ShouldBeEmpty();
        Ui.CloseCore(window, reason, isProgrammatic: isForced, ignoreCancel: isForced);

        _isClosed.ShouldBeTrue();
        app.HasQuestion.ShouldBe(isAsking);
        var draft = _vera.Saved.List().ShouldHaveSingleItem();
        (draft.What, draft.IsDraft).ShouldBe((Text, true));
    });

    [Fact]
    public Task When_the_computer_shuts_down_during_a_run_the_draft_is_kept() => WithVera(async (app, window) =>
    {
        app.Show(new StepsViewModel(app, _vera.Session, Text, Plan));
        Run(app);
        app.Talk.Vera("Step 1 couldn't be done, so I try another way.");

        Ui.CloseCore(window, WindowCloseReason.OSShutdown, isProgrammatic: false, ignoreCancel: false);

        _isClosed.ShouldBeTrue();
        _vera.Saved.List().ShouldHaveSingleItem().Talk!.Count.ShouldBeGreaterThan(0);
    });

    [Theory]
    [InlineData(WindowCloseReason.Undefined, true)]
    [InlineData(WindowCloseReason.WindowClosing, true)]
    [InlineData(WindowCloseReason.OwnerWindowClosing, true)]
    [InlineData(WindowCloseReason.ApplicationShutdown, false)]
    [InlineData(WindowCloseReason.OSShutdown, false)]
    public void It_depends_on_why_VERA_closes(WindowCloseReason reason, bool asks)
    {
        MainWindow.AsksFirst(reason, canCloseNow: false).ShouldBe(asks);
        MainWindow.AsksFirst(reason, canCloseNow: true).ShouldBeFalse();
    }

    [Theory]
    [InlineData(Reply.Stay)]
    [InlineData(Reply.No)]
    public Task Closing_while_VERA_writes_the_steps_asks_first(Reply reply) => WithVera(async (app, window) =>
    {
        var (asked, stopped, answer) = (false, false, new TaskCompletionSource<StepProposal>());
        _vera.Session.Write = (_, ct) =>
        {
            ct.Register(() => stopped = true);
            asked = true;
            return answer.Task.WaitAsync(ct);
        };
        var write = await WritingAsync(app, Text);
        var making = write.MakeStepsCommand.RunAsync();

        // Asked on another thread: when that is busy, VERA can close before there is anything to stop.
        await FlowTests.Until(() => asked);

        window.Close();
        (stopped, _screen.Window is FloatingWindow { IsVisible: true }).ShouldBe((false, true));
        await AnswerAsync(app, Unsaved, reply);

        if (reply == Reply.Stay)
        {
            answer.SetResult(new StepProposal("", Plan.Steps));
            await making;
            app.Page.ShouldBeOfType<StepsViewModel>();
            ShouldBeOpen(window);
        }
        else
        {
            await UntilClosedAsync();
        }

        stopped.ShouldBe(reply == Reply.No);
    });

    // Nothing is lost: the steps can be made again.
    [Fact]
    public Task The_steps_that_come_while_it_asks_leave_no_draft() => WithVera(async (app, window) =>
    {
        var answer = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => answer.Task;
        var making = (await WritingAsync(app, Text)).MakeStepsCommand.RunAsync();

        window.Close();
        answer.SetResult(new StepProposal("", Plan.Steps));
        await making;
        app.Keeper.KeepDraft(app.Page.ShouldBeOfType<StepsViewModel>().Snapshot());
        ShouldBeOpen(window);
        await AnswerAsync(app, Unsaved, Reply.Yes);
        await UntilClosedAsync();

        var saved = _vera.Saved.List().ShouldHaveSingleItem();
        (saved.What, saved.IsDraft).ShouldBe((Text, false));
        saved.Steps.ShouldBeEmpty();
    });

    [Fact]
    public Task Closing_while_another_question_is_open_waits_for_it() => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        var other = app.AskAsync("Go ahead?", ct: TestContext.Current.CancellationToken);

        window.Close();
        app.Question!.Text.ShouldBe("Go ahead?");
        _isClosed.ShouldBeFalse();
        app.Question.Close(Reply.Yes);

        (await other).ShouldBeTrue();
        await FlowTests.Until(() => app.Question?.Text == Unsaved);
        await AnswerAsync(app, Unsaved, Reply.No);
        await UntilClosedAsync();
    });

    // The other app still opens, and nobody has to say it twice.
    [Fact]
    public Task A_test_that_may_go_already_isnt_asked_about_again() => WithVera(async (app, window) =>
    {
        var write = await WritingAsync(app, Text);
        app.Keeper.KeepDraft(write.Snapshot());
        var opens = new TaskCompletionSource();
        _vera.Opening = () => opens.Task;
        await app.OpenFromIconAsync(_vera.Running[1]);
        var leaving = app.TakeOfferCommand.RunAsync();
        await AnswerAsync(app, "Save this test before you leave it?", Reply.No);
        app.IsOpening.ShouldBeTrue();

        window.Close();

        app.HasQuestion.ShouldBeFalse();
        await UntilClosedAsync();
        _vera.Saved.List().ShouldBeEmpty();
        opens.SetResult();
        await leaving;
    });

    // Cmd+Q, or Quit in the Dock: the whole app is asked, and only the main window could still say no after that.
    [Fact]
    public Task Quitting_on_a_Mac_asks_too() => WithVera(async (app, window) =>
    {
        var (desktop, held) = QuitOn(window);
        desktop.TryShutdown();
        held().ShouldBeFalse();

        await WritingAsync(app, Text);
        desktop.TryShutdown();
        desktop.TryShutdown();
        held().ShouldBeTrue();
        await AnswerAsync(app, Unsaved, Reply.Stay);
        ShouldBeOpen(window);
        window.IconShown.ShouldNotBeNull().IsVisible.ShouldBeTrue();

        desktop.TryShutdown();
        await AnswerAsync(app, Unsaved, Reply.No);
        await UntilClosedAsync();

        // Now the app ends, which asks once more.
        desktop.TryShutdown();
        held().ShouldBeFalse();
    });

    [Fact]
    public Task Quitting_on_a_Mac_during_a_run_asks_in_the_window_over_the_app() => WithVera(async (app, window) =>
    {
        var (desktop, held) = QuitOn(window);
        Run(app);

        desktop.TryShutdown();
        held().ShouldBeTrue();
        ShouldRunOn(app, window);
        await AnswerAsync(app, Running, Reply.Yes);

        await UntilClosedAsync();
        _vera.Past.List().ShouldHaveSingleItem();
    });

    [Fact]
    public Task A_Mac_that_shuts_down_isnt_held_up() => WithVera(async (app, window) =>
    {
        await WritingAsync(app, Text);
        var request = new ShutdownRequestedEventArgs();
        typeof(ShutdownRequestedEventArgs).GetProperty("IsOSShutdown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(request, true);

        window.OnShutdownRequested(null, request);

        (request.Cancel, app.HasQuestion).ShouldBe((false, false));
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeTrue();
    });

    // An Avalonia update can rename what tells it; Cmd+Q must still work then.
    [Fact]
    public void A_Mac_shutdown_that_cant_be_told_is_asked_like_a_quit()
    {
        MainWindow.ReadsAsShutdown(() => true).ShouldBeTrue();
        MainWindow.ReadsAsShutdown(() => throw new MissingMethodException()).ShouldBeFalse();
    }

    private Task WithVera(Func<AppViewModel, MainWindow, Task> test) => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        await app.StartAsync();
        var window = new MainWindow(app, _ => null, _screen);
        window.Closed += (_, _) => _isClosed = true;
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await test(app, window);
        }
        finally
        {
            Ui.Close(window);
        }
    });

    private static async Task<WriteTestViewModel> WritingAsync(AppViewModel app, string text)
    {
        await app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)app.Page!;
        write.Text = text;
        return write;
    }

    private static async Task SavedAsync(AppViewModel app)
    {
        var saving = (await WritingAsync(app, Text)).SaveCommand.RunAsync();
        app.Question!.Close(Reply.Yes);
        await saving;
    }

    /// <summary>A test that goes on until it is stopped or <see cref="_ends"/>.</summary>
    private void Run(AppViewModel app)
    {
        _vera.Session.Run = async (_, _, ct) =>
        {
            using var stop = ct.Register(() => _ends.TrySetResult());
            return await UntilEndAsync() with { StoppedByTester = ct.IsCancellationRequested };
        };
        app.RunTest(_vera.Session, Text, Plan);
        Dispatcher.UIThread.RunJobs();
    }

    private async Task<TestResult> UntilEndAsync()
    {
        await _ends.Task;
        return FakeSession.Passed(Plan);
    }

    /// <summary>What a Mac asks when VERA is quit. It always gets a no in the end: a yes would end the window's thread of all tests.</summary>
    /// <returns>What to quit with, and whether VERA held the last one up.</returns>
    private static (ClassicDesktopStyleApplicationLifetime Desktop, Func<bool> Held) QuitOn(MainWindow window)
    {
        var held = false;
        var desktop = new ClassicDesktopStyleApplicationLifetime { MainWindow = window };
        desktop.ShutdownRequested += window.OnShutdownRequested;
        desktop.ShutdownRequested += (_, e) => (held, e.Cancel) = (e.Cancel, true);
        return (desktop, () => held);
    }

    private static async Task AnswerAsync(AppViewModel app, string text, Reply reply)
    {
        var question = app.Question.ShouldNotBeNull();
        question.Text.ShouldBe(text);
        question.Close(reply);
        await FlowTests.Until(() => app.Question != question);
    }

    private static List<string> QuestionsFromNow(AppViewModel app)
    {
        var asked = new List<string>();
        app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(app.Question) && app.Question is { } question)
            {
                asked.Add(question.Text);
            }
        };
        return asked;
    }

    private void ShouldRunOn(AppViewModel app, MainWindow window)
    {
        app.Page.ShouldBeOfType<RunViewModel>().IsStopping.ShouldBeFalse();
        (_isClosed, window.IsVisible, _screen.Window is FloatingWindow { IsVisible: true }).ShouldBe((false, false, true));
    }

    private void ShouldBeOpen(MainWindow window) =>
        (_isClosed, window.IsVisible, window.WindowState).ShouldBe((false, true, WindowState.Normal));

    private Task UntilClosedAsync() => FlowTests.Until(() => _isClosed);
}
