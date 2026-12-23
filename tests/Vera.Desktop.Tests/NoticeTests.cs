using System.Globalization;

using Avalonia.Threading;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

/// <summary>The computer says when a test is done, and makes a sound when VERA needs the tester. Never in a way that gets into VERA's pictures.</summary>
[Collection(Ui.Collection)]
public sealed class NoticeTests : IDisposable
{
    private const string Text = "Insert a rectangle";

    private static readonly TestPlan Plan = new(FakeSession.Steps("click Insert", "expect the rectangle"), LookAgain: false, ProposedByVera: true);

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;
    private readonly FloatingScreen _screen = new(null!);

    public NoticeTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Theory]
    [InlineData(Verdict.Passed, "Passed")]
    [InlineData(Verdict.Failed, "Found a problem")]
    [InlineData(Verdict.Inconclusive, "VERA couldn't finish")]
    public async Task A_test_that_is_done_is_told_once(Verdict verdict, string headline)
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Verdict = verdict });

        await RunAsync();

        _vera.Notified.ShouldBe([(headline, "Word · Insert a rectangle")]);
        _vera.Chimed.ShouldBe(0);
    }

    [Fact]
    public async Task A_test_that_broke_off_is_told_too()
    {
        _vera.Session.Run = (_, _, _) => throw new InvalidOperationException("Word was closed.");

        await RunAsync();

        _vera.Notified.ShouldBe([("VERA couldn't finish", "Word · Insert a rectangle")]);
    }

    [Fact]
    public async Task A_saved_test_is_told_by_its_name()
    {
        await _app.WriteTestAsync(new RunningAppInfo(9, "notepad.exe", "Notes"));
        _app.Keeper.Save(new SavedTest("", "notepad.exe", default, Text), "Rectangle", asNew: false);

        await FlowTests.RunToEndAsync(_app, () => _app.RunTest(_vera.Reopened!, Text, Plan));

        _vera.Notified.ShouldBe([("Passed", "Notepad · Rectangle")]);
    }

    [Theory]
    [InlineData("Say \"hi\"\r\nand  then\n\t'bye' `$HOME`", "Word · Say \"hi\" and then 'bye' `$HOME`")]
    [InlineData("-e \"beep\"", "Word · -e \"beep\"")]
    public async Task What_is_told_is_one_line(string name, string told)
    {
        await RunAsync(name);

        _vera.Notified.ShouldHaveSingleItem().Text.ShouldBe(told);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("🙂")]
    [InlineData("a🙂")]
    [InlineData("two words\n")]
    [InlineData("ab🇷🇴")]
    [InlineData("a👩‍👩‍👧")]
    public async Task What_is_told_is_short(string part)
    {
        await RunAsync(string.Concat(Enumerable.Repeat(part, 5000 / part.Length)));

        var text = _vera.Notified.ShouldHaveSingleItem().Text;
        text.Length.ShouldBeInRange(115, 120);
        text.ShouldEndWith("…");

        // Half an emoji is none, and a part of a flag or of a family is another sign.
        Signs(text["Word · ".Length..^1]).ShouldBeSubsetOf(Signs(part));
    }

    // The window that floats over the app is gone, and VERA's own is back: nothing takes pictures any more.
    [Fact]
    public Task Notified_only_after_the_run_is_over() => WithWindow(async window =>
    {
        var goOn = new TaskCompletionSource();
        var isOver = false;
        _vera.Session.Run = async (plan, _, _) =>
        {
            await goOn.Task;
            isOver = true;
            return FakeSession.Passed(plan);
        };
        List<(bool IsOver, bool Floats, bool Shows, bool HasResult)> then = [];
        _vera.Notifying = () => then.Add((isOver, _screen.Window is not null, window.IsVisible, _app.Page is ResultViewModel));

        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();
        await FlowTests.Until(() => _vera.Session.Plans.Count == 1);
        _screen.Window.ShouldNotBeNull();
        then.ShouldBeEmpty();
        goOn.SetResult();
        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);

        then.ShouldBe([(true, false, true, true)]);
    });

    [Fact]
    public async Task A_test_the_tester_stopped_is_not_told()
    {
        _vera.Session.Run = async (plan, _, ct) =>
        {
            await UntilStoppedAsync(ct);
            return FakeSession.Passed(plan) with { Verdict = Verdict.Inconclusive, StoppedByTester = true };
        };

        await FlowTests.RunToEndAsync(_app, () =>
        {
            _app.RunTest(_vera.Session, Text, Plan);
            ((RunViewModel)_app.Page!).Stop();
        });

        _vera.Notified.ShouldBeEmpty();
    }

    // Its last step was done already when the tester pressed Stop.
    [Fact]
    public async Task A_test_that_passed_while_the_tester_stopped_it_is_not_told()
    {
        _vera.Session.Run = async (plan, _, ct) =>
        {
            await UntilStoppedAsync(ct);
            return FakeSession.Passed(plan);
        };

        await FlowTests.RunToEndAsync(_app, () =>
        {
            _app.RunTest(_vera.Session, Text, Plan);
            ((RunViewModel)_app.Page!).Stop();
        });

        ((ResultViewModel)_app.Page!).Headline.ShouldBe("Passed");
        _vera.Notified.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_test_stopped_by_closing_VERA_is_not_told(bool outlastsVera) => WithWindow(async window =>
    {
        _app.TimeToStop = outlastsVera ? TimeSpan.Zero : TimeSpan.FromSeconds(30);
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        var goOn = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, ct) =>
        {
            await (outlastsVera ? goOn.Task : UntilStoppedAsync(ct));
            return FakeSession.Passed(plan);
        };
        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();

        window.Close();
        await FlowTests.Until(() => _app.HasQuestion);
        await _app.Question!.YesCommand.RunAsync();
        await FlowTests.Until(() => isClosed);
        goOn.TrySetResult();
        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);

        _vera.Notified.ShouldBeEmpty();
    });

    [Fact]
    public Task Closing_VERA_takes_the_notification_away() => WithWindow(async window =>
    {
        await RunAsync();
        _vera.Notified.Count.ShouldBe(1);
        var before = _vera.Cleared;
        _vera.Gone = Never;

        // Without waiting for it.
        window.Close();

        _vera.Cleared.ShouldBe(before + 1);
    });

    // It could cover the app's buttons, or get into the next picture.
    [Fact]
    public async Task A_question_during_a_run_is_only_a_sound()
    {
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            await screen.AskAsync("VERA is about to click button \"Delete\". Go ahead?", ct);
            return FakeSession.Passed(plan);
        };

        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();
        await FlowTests.Until(() => _app.HasQuestion);

        (_vera.Chimed, _vera.Notified.Count).ShouldBe((1, 0));
        await _app.Question!.YesCommand.RunAsync();
        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);
        (_vera.Chimed, _vera.Notified.Count).ShouldBe((1, 1));
    }

    [Fact]
    public async Task What_the_tester_started_makes_no_sound()
    {
        var goOn = new TaskCompletionSource();
        var asksLate = false;
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            await goOn.Task;

            // Stopped already: nobody gets to see this question.
            asksLate = ct.IsCancellationRequested;
            await screen.AskAsync("Go ahead?", ct);
            return FakeSession.Passed(plan) with { StoppedByTester = true };
        };
        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();

        var asking = run.AskToStopAsync("Stop the test?", "Stop");
        await FlowTests.Until(() => _app.HasQuestion);
        await _app.Question!.YesCommand.RunAsync();
        await asking;
        goOn.SetResult();
        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);

        asksLate.ShouldBeTrue();
        _vera.Chimed.ShouldBe(0);
    }

    [Theory]
    [InlineData("a question", 1)]
    [InlineData("a problem", 1)]
    [InlineData("a model that doesn't answer", 1)]
    [InlineData("steps", 0)]
    [InlineData("stopped by the tester", 0)]
    public async Task VERA_calls_only_when_it_has_no_steps(string what, int chimed)
    {
        var write = await WritingAsync();
        _vera.Session.Write = (_, _) => what switch
        {
            "a question" => Task.FromResult(new StepProposal("Which document?", []) { Sheet = new TaskSheet("", null, [], [], "Which document?") }),
            "a problem" => Task.FromResult(new StepProposal("", [], "the reply was empty.")),
            "steps" => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert"))),
            "stopped by the tester" => Stop(),
            _ => throw new InvalidOperationException("No answer."),
        };

        await write.MakeStepsCommand.RunAsync();

        write.IsWorking.ShouldBeFalse();
        (_vera.Chimed, _vera.Notified.Count).ShouldBe((chimed, 0));

        Task<StepProposal> Stop()
        {
            write.BackCommand.Execute();
            throw new OperationCanceledException();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_last_notification_goes_before_VERA_looks_at_the_app(bool isOn)
    {
        _vera.Settings = _vera.Settings with { Notify = isOn };
        List<int> cleared = [];
        _vera.Session.Write = (_, _) =>
        {
            cleared.Add(_vera.Cleared);
            return Task.FromResult(new StepProposal("", Plan.Steps));
        };
        _vera.Session.Run = (plan, _, _) =>
        {
            cleared.Add(_vera.Cleared);
            return Task.FromResult(FakeSession.Passed(plan));
        };
        var write = await WritingAsync();

        await write.MakeStepsCommand.RunAsync();
        await FlowTests.RunToEndAsync(_app, () => ((StepsViewModel)_app.Page!).RunCommand.RunAsync());
        await FlowTests.RunToEndAsync(_app, () => ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync());

        cleared.ShouldBe([1, 2, 3]);
        _vera.Cleared.ShouldBe(3);
    }

    [Fact]
    public async Task A_run_starts_when_the_notification_is_gone()
    {
        var gone = new TaskCompletionSource();
        _vera.Gone = gone.Task;
        var isGone = false;
        _vera.Session.Run = (plan, _, _) =>
        {
            isGone = gone.Task.IsCompleted;
            return Task.FromResult(FakeSession.Passed(plan));
        };

        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();
        (run.Activity, run.CanPressEsc, run.IsStopping).ShouldBe(("Starting…", true, false));
        gone.SetResult();
        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);

        isGone.ShouldBeTrue();
        _vera.Notified.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_run_that_waits_for_the_notification_stops_at_once(bool byEsc)
    {
        _vera.Gone = Never;
        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();

        if (byEsc)
        {
            _vera.Esc.ShouldNotBeNull()();
        }
        else
        {
            await run.StopCommand.RunAsync();
        }

        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);
        _vera.Session.Plans.ShouldBeEmpty();
        _vera.Notified.ShouldBeEmpty();
        var kept = _vera.Past.List().ShouldHaveSingleItem();
        (kept.StoppedByTester, kept.Problem).ShouldBe((true, null));
    }

    [Fact]
    public async Task Steps_are_written_when_the_notification_is_gone()
    {
        var gone = new TaskCompletionSource();
        _vera.Gone = gone.Task;
        var isGone = false;
        _vera.Session.Write = (_, _) =>
        {
            isGone = gone.Task.IsCompleted;
            return Task.FromResult(new StepProposal("", Plan.Steps));
        };
        var write = await WritingAsync();

        var making = write.MakeStepsCommand.RunAsync();
        (write.IsWorking, write.Working).ShouldBe((true, "VERA is looking at Word…"));
        gone.SetResult();
        await making;

        isGone.ShouldBeTrue();
        _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    [Fact]
    public async Task Steps_that_wait_for_the_notification_stop_at_once()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", Plan.Steps, More: true));
        var write = await WritingAsync();
        await write.MakeStepsCommand.RunAsync();
        await ((StepsViewModel)_app.Page!).BackCommand.RunAsync();
        write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.HasStepsBefore.ShouldBeTrue();
        _vera.Gone = Never;
        write.Text = "Insert a circle";

        var making = write.MakeStepsCommand.RunAsync();
        write.BackCommand.Execute();
        await making.WaitAsync(TestContext.Current.CancellationToken);

        (write.IsWorking, write.Error, _app.Page).ShouldBe((false, null, write));
        _vera.Session.Asked.ShouldBe([Text]);
        _vera.Chimed.ShouldBe(0);

        // The model never heard of the circle, so the steps before still go on.
        write.Text = Text;
        write.HasStepsBefore.ShouldBeTrue();
    }

    [Fact]
    public async Task Off_means_nothing_but_still_cleared()
    {
        _vera.Settings = _vera.Settings with { Notify = false };
        var write = await WritingAsync();
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document?", []));
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            await screen.AskAsync("Go ahead?", ct);
            return FakeSession.Passed(plan);
        };

        await write.MakeStepsCommand.RunAsync();
        _app.RunTest(_vera.Session, Text, Plan);
        var run = _app.Page.ShouldBeOfType<RunViewModel>();
        await FlowTests.Until(() => _app.HasQuestion);
        await _app.Question!.YesCommand.RunAsync();
        await run.Ended.WaitAsync(TestContext.Current.CancellationToken);

        (_vera.Notified.Count, _vera.Chimed, _vera.Cleared).ShouldBe((0, 0, 2));
    }

    [Fact]
    public async Task It_is_turned_off_in_Settings()
    {
        var settings = new SettingsViewModel(_app);
        settings.TellWhenDone.ShouldBeTrue();

        settings.TellWhenDone = false;

        _vera.Settings.Notify.ShouldBeFalse();
        await RunAsync();
        _vera.Notified.ShouldBeEmpty();
        settings.TellWhenDone = true;
        await RunAsync();
        _vera.Notified.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Old_settings_files_have_it_on()
    {
        var path = Path.Combine(_vera.FolderPath, "settings.json");
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(path, """{"SelectedProfile":"local","AskBeforeRisky":false}""", TestContext.Current.CancellationToken);

        var settings = await new UserSettingsStore(path).LoadAsync(TestContext.Current.CancellationToken);

        (settings.Notify, settings.AskBeforeRisky).ShouldBe((true, false));
    }

    private static Task Never => new TaskCompletionSource().Task;

    // What a reader sees as one sign.
    private static List<string> Signs(string text)
    {
        List<string> signs = [];
        for (var all = StringInfo.GetTextElementEnumerator(text); all.MoveNext();)
        {
            signs.Add(all.GetTextElement());
        }

        return signs;
    }

    private Task RunAsync(string name = Text) => FlowTests.RunToEndAsync(_app, () => _app.RunTest(_vera.Session, name, Plan));

    private async Task<WriteTestViewModel> WritingAsync()
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = Text;
        return write;
    }

    private static async Task UntilStoppedAsync(CancellationToken ct)
    {
        var stopped = new TaskCompletionSource();
        await using var stop = ct.Register(stopped.SetResult);
        await stopped.Task;
    }

    private Task WithWindow(Func<MainWindow, Task> test) => Ui.RunAsync(async () =>
    {
        await _app.StartAsync();
        var window = new MainWindow(_app, _ => null, _screen);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await test(window);
        }
        finally
        {
            Ui.Close(window);
        }
    });
}
