using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

/// <summary>Several saved tests, one after another: which ones run, what is said of those that can't, and how the whole row is stopped.</summary>
[Collection(Ui.Collection)]
public sealed class SeriesTests : IDisposable
{
    private const string Closing = "A test is running. Stop it and close VERA?";
    private const string Leaving = "Save this test before you leave it?";
    private const string StoppedByTester = "Not run · You stopped the tests.";

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;
    private readonly FloatingScreen _screen = new(null!);

    // One for each time an app was opened.
    private readonly List<FakeSession> _sessions = [];

    // What the test in the session of this number does.
    private Func<int, TestPlan, ITestScreen, CancellationToken, Task<TestResult>> _run = (_, plan, _, _) => Task.FromResult(FakeSession.Passed(plan));

    private bool _isClosed;

    public SeriesTests()
    {
        _app = _vera.NewApp();
        _vera.NewSession = app =>
        {
            var number = _sessions.Count;
            _sessions.Add(new FakeSession(app) { Run = (plan, screen, ct) => _run(number, plan, screen, ct) });
            return _sessions[number];
        };
    }

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task The_ticked_tests_run_in_the_order_of_the_list()
    {
        Keep("One", "click 1");
        Keep("Two", "click 2");
        Keep("Three", "click 3");
        Keep("Four", "click 4");
        var page = await OpenAsync();
        page.RunText.ShouldBeNull();

        page.Rows[3].IsPicked = true;
        page.RunText.ShouldBe("Run 1 test");
        page.Rows[0].IsPicked = true;
        page.Rows[1].IsPicked = true;
        page.RunText.ShouldBe("Run 3 tests");
        page.Rows[1].IsPicked = false;
        page.RunText.ShouldBe("Run 2 tests");
        await page.RunCommand.RunAsync();

        var row = _app.Page.ShouldBeOfType<SeriesViewModel>();
        row.Rows.Select(r => (r.Name, r.Ending, r.Details)).ShouldBe([("One", Ending.Passed, "Word · Passed"), ("Four", Ending.Passed, "Word · Passed")]);
        (row.Headline, row.Ending).ShouldBe(("2 of 2 passed", Ending.Passed));

        // Each in a session of its own.
        _sessions.Select(s => s.Plans.ShouldHaveSingleItem().Steps.ShouldHaveSingleItem().ToString()).ShouldBe(["click 1", "click 4"]);
        _vera.Past.List().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Ticks_belong_to_the_test_whatever_the_page_shows()
    {
        for (var i = 1; i <= 60; i++)
        {
            Keep($"Test {i}", $"click {i}");
        }

        var page = await OpenAsync();
        page.Rows[0].IsPicked = true;
        page.Search = "test 60";
        page.Rows.ShouldHaveSingleItem().IsPicked = true;
        page.RunText.ShouldBe("Run 2 tests");
        page.Search = "";
        await page.MoreCommand.RunAsync();
        Ticked().ShouldBe(["Test 1", "Test 60"]);

        // The rows are made anew.
        await RenameAsync(page.Rows[59], "Last");
        Ticked().ShouldBe(["Test 1", "Last"]);

        page.Rows[1].IsPicked = true;
        await page.Rows[1].DeleteCommand.RunAsync();
        page.RunText.ShouldBe("Run 2 tests");
        await page.UndoCommand.RunAsync();
        page.RunText.ShouldBe("Run 3 tests");
        await page.Rows[1].DeleteCommand.RunAsync();
        page.Search = "last";
        await page.RunCommand.RunAsync();

        _app.Page.ShouldBeOfType<SeriesViewModel>().Rows.Select(r => r.Name).ShouldBe(["Test 1", "Last"]);

        // As leaving the page does.
        _vera.Saved.List().Count.ShouldBe(59);

        List<string> Ticked() => [.. page.Rows.Where(r => r.IsPicked).Select(r => r.Name)];
    }

    [Theory]
    [InlineData("the app is closed", "Word isn't open.")]
    [InlineData("no steps", "VERA has to write its steps first: open it and press Make the steps.")]
    [InlineData("only an empty step", "VERA has to write its steps first: open it and press Make the steps.")]
    [InlineData("more steps to write", "VERA has to write its steps first: open it and press Make the steps.")]
    [InlineData("a step VERA doesn't know", "A step can't be read: open the test and fix it.")]
    [InlineData("an empty step between", "A step can't be read: open the test and fix it.")]
    [InlineData("deleted meanwhile", "That test was deleted meanwhile.")]
    [InlineData("unreadable right now", "That test can't be read right now. Try again in a moment.")]
    [InlineData("it can't be opened", "Word doesn't answer.")]
    public async Task What_cant_run_says_why_and_the_next_one_goes_on(string what, string why)
    {
        var first = what switch
        {
            "no steps" => Keep("First"),
            "only an empty step" => Keep("First", " "),
            "a step VERA doesn't know" => Keep("First", "click Insert", "dance"),
            "an empty step between" => Keep("First", "click Insert", " "),
            "more steps to write" => _vera.Saved.Save(Keep("First", "click Insert") with { LookAgain = true }),
            _ => Keep("First", "click Insert"),
        };
        var second = _vera.Saved.Save(Keep("Second", "click 2") with { App = "opera.exe" });
        switch (what)
        {
            case "the app is closed":
                _vera.Running.Remove(FakeVera.Word);
                break;
            case "deleted meanwhile":
                _vera.Saved.Delete(first.Id!);
                break;
            case "unreadable right now":
                await File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "saved", $"{first.Id}.json"), "{", TestContext.Current.CancellationToken);
                break;
            case "it can't be opened":
                _vera.Opening = () => _vera.Opened == 1 ? throw new InvalidOperationException("Word doesn't answer.") : Task.CompletedTask;
                break;
        }

        var row = await RunAsync(first, second);

        row.Rows.Select(r => (r.Name, r.Ending, r.Details)).ShouldBe([("First", null, $"Not run · {why}"), ("Second", Ending.Passed, "Opera · Passed")]);
        row.Rows.Select(r => r.OpenCommand.CanExecute()).ShouldBe([false, true]);
        (row.Headline, row.Ending).ShouldBe(("1 of 2 passed", Ending.Unfinished));
        _sessions.ShouldHaveSingleItem().App.Name.ShouldBe("opera.exe");
        _vera.Past.List().ShouldHaveSingleItem().Title.ShouldBe("Second");
    }

    [Theory]
    [InlineData("Passed Passed", "2 of 2 passed", Ending.Passed)]
    [InlineData("Failed Passed", "1 of 2 passed", Ending.Problem)]
    [InlineData("Inconclusive Failed", "0 of 2 passed", Ending.Problem)]
    [InlineData("Passed Inconclusive", "1 of 2 passed", Ending.Unfinished)]
    [InlineData("Broken Passed", "1 of 2 passed", Ending.Unfinished)]
    public async Task A_test_that_goes_wrong_doesnt_stop_the_row(string verdicts, string headline, Ending ending)
    {
        _run = (number, plan, _, _) => verdicts.Split(' ')[number] is "Broken" ? throw new InvalidOperationException("Word was closed.")
            : Task.FromResult(FakeSession.Passed(plan) with { Verdict = Enum.Parse<Verdict>(verdicts.Split(' ')[number]) });

        var row = await RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));

        (row.Headline, row.Ending, _vera.Past.List().Count).ShouldBe((headline, ending, 2));
    }

    // A safety rule hangs on who wrote the steps, and "Last time" on which saved test it was.
    [Fact]
    public async Task Each_test_runs_as_it_was_saved()
    {
        var sheet = new TaskSheet("A rectangle can be inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"])], []);
        var first = _vera.Saved.Save(Keep("Rectangle", "click Insert", "expect the rectangle") with
        {
            ProposedByVera = true,
            Sheet = sheet,
            Note = "Word shows another document.",
            Asked = ["Insert a rectangle"],
            What = "In a new document",
            Talk = [new TalkLine(false, "Insert a rectangle", DateTimeOffset.Now)],
            LeftOut = ["It is red."],
        });
        var second = Keep("Circle", "click 2");

        await RunAsync(first, second);

        var plan = _sessions[0].Plans.ShouldHaveSingleItem();
        (plan.ProposedByVera, plan.LookAgain, plan.Sheet?.Goal, plan.Note).ShouldBe((true, false, sheet.Goal, "Word shows another document."));
        _sessions[1].Plans.ShouldHaveSingleItem().ProposedByVera.ShouldBeFalse();
        var (circle, rectangle) = (Past("Circle"), Past("Rectangle"));
        (rectangle.Name, rectangle.SavedId, rectangle.ProposedByVera).ShouldBe(("Insert a rectangle", first.Id, true));
        (circle.Name, circle.SavedId, circle.ProposedByVera).ShouldBe(("Circle's task", second.Id, false));

        // What was said of one isn't said of the other.
        rectangle.Talk!.Select(l => l.Text).ShouldBe(["Insert a rectangle", "Run the test. Left out: It is red.", "Passed. Word did what you expected."]);
        circle.Talk!.Select(l => l.Text).ShouldBe(["Run the test.", "Passed. Word did what you expected."]);
        _app.Talk.Lines.ShouldBeEmpty();
    }

    [Fact]
    public async Task Each_test_is_read_again_right_before_it_runs()
    {
        var (first, second, third) = (Keep("One", "click 1"), Keep("Two", "click 2"), Keep("Three", "click 3"));
        _run = (number, plan, _, _) =>
        {
            if (number == 0)
            {
                // Another window of VERA.
                using var other = new FakeVera(_vera.FolderPath);
                other.Saved.Save(second with { Name = "Second", Steps = ["click B"], When = DateTimeOffset.Now });
                other.Saved.Delete(third.Id!);
            }

            return Task.FromResult(FakeSession.Passed(plan));
        };

        var row = await RunAsync(first, second, third);

        row.Rows.Select(r => (r.Name, r.Details)).ShouldBe([("One", "Word · Passed"), ("Second", "Word · Passed"), ("Three", "Not run · That test was deleted meanwhile.")]);
        _sessions[1].Plans.ShouldHaveSingleItem().Steps.ShouldHaveSingleItem().ToString().ShouldBe("click B");
        Past("Second").SavedId.ShouldBe(second.Id);
    }

    [Fact]
    public async Task The_app_restarted_between_two_tests_is_found()
    {
        var again = FakeVera.Word with { ProcessId = 70 };
        _run = (_, plan, _, _) =>
        {
            _vera.Running[0] = again;
            return Task.FromResult(FakeSession.Passed(plan));
        };

        var row = await RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));

        row.Headline.ShouldBe("2 of 2 passed");
        _sessions.Select(s => s.App).ShouldBe([FakeVera.Word, again]);
    }

    [Fact]
    public async Task One_question_of_the_second_test_is_asked()
    {
        var answers = new List<bool>();
        _run = async (number, plan, screen, ct) =>
        {
            if (number == 1)
            {
                answers.Add(await screen.AskAsync("Go ahead?", ct));
            }

            return FakeSession.Passed(plan);
        };
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));

        await FlowTests.Until(() => _app.HasQuestion);
        (_app.Question!.Text, _vera.Chimed).ShouldBe(("Go ahead?", 1));
        _app.Question.Close(Reply.Yes);
        await running;

        answers.ShouldBe([true]);
        Past("Two").Talk!.Select(l => l.Text).ShouldBe(["Run the test.", "Go ahead?", "Yes.", "Passed. Word did what you expected."]);
        Past("One").Talk!.Select(l => l.Text).ShouldNotContain("Go ahead?");
    }

    [Theory]
    [InlineData("Stop")]
    [InlineData("Esc")]
    public async Task A_row_that_is_stopped_says_what_didnt_run(string how)
    {
        _run = async (number, plan, _, ct) => number == 0 ? FakeSession.Passed(plan) : await UntilStoppedAsync(plan, ct);
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"), Keep("Three", "click 3"));
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);

        var run = _app.Page.ShouldBeOfType<RunViewModel>();
        (run.InRow, run.IsStopping, run.CanPressEsc).ShouldBe(("Test 2 of 3", false, true));
        Stop(how);
        (run.IsStopping, run.Activity, run.StopCommand.CanExecute()).ShouldBe((true, "Stopping…", false));
        var row = await running;

        row.Rows.Select(r => (r.Ending, r.Details)).ShouldBe([(Ending.Passed, "Word · Passed"), (Ending.Stopped, "Word · You stopped the test"), (null, StoppedByTester)]);
        (row.Headline, row.Ending, _sessions.Count).ShouldBe(("1 of 3 passed", Ending.Stopped, 2));
        Past("Two").StoppedByTester.ShouldBeTrue();
        Past("Two").Talk!.Select(l => l.Text).ShouldContain("Stop.");
        _vera.Past.List().Count.ShouldBe(2);

        // The tester knows. And Esc is the app's again.
        _vera.Notified.ShouldBeEmpty();
        _vera.Esc.ShouldBeNull();
    }

    // The first one is over and the app of the second is still being opened: what shows is the first one.
    [Theory]
    [InlineData("Stop")]
    [InlineData("Esc")]
    public async Task Stopped_between_two_tests_the_next_one_doesnt_start(string how)
    {
        var opens = HoldOpening(2);
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"), Keep("Three", "click 3"));
        await FlowTests.Until(() => _vera.Opened == 2);

        Stop(how);
        _app.Page.ShouldBeOfType<RunViewModel>().Activity.ShouldBe("Stopping…");
        opens.SetResult();
        var row = await running;

        row.Rows.Select(r => r.Details).ShouldBe(["Word · Passed", StoppedByTester, StoppedByTester]);
        row.Ending.ShouldBe(Ending.Stopped);
        _sessions.Sum(s => s.Plans.Count).ShouldBe(1);
        _vera.Past.List().ShouldHaveSingleItem().StoppedByTester.ShouldBeFalse();
        _vera.Notified.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_whole_row_is_told_once()
    {
        _run = (number, plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Verdict = number == 1 ? Verdict.Failed : Verdict.Passed });
        List<bool> hasResult = [];
        _vera.Notifying = () => hasResult.Add(_app.Page is SeriesViewModel);

        await RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"), _vera.Saved.Save(Keep("Cats", "click 3") with { App = "opera.exe" }), Keep("Later"));

        _vera.Notified.ShouldBe([("2 of 4 passed", "Word, Opera")]);
        hasResult.ShouldBe([true]);

        // Each of them waited until the last notification was gone.
        _vera.Cleared.ShouldBe(3);
    }

    [Fact]
    public async Task A_run_that_couldnt_be_kept_is_told_in_its_line()
    {
        var (one, two) = (Keep("One", "click 1"), Keep("Two", "click 2"));
        await BlockPastAsync();

        var row = await RunAsync(one, two);

        row.Rows.Select(r => r.Details).ShouldAllBe(d => d == "Word · Passed · This test couldn't be saved, so it won't be in your past tests.");
        row.Headline.ShouldBe("2 of 2 passed");
        await row.Rows[0].OpenCommand.RunAsync();
        var result = _app.Page.ShouldBeOfType<ResultViewModel>();
        result.Headline.ShouldBe("Passed");

        // As after a single run: it says so, and it isn't shown as one of the past tests.
        result.Notice.ShouldBe("This test couldn't be saved, so it won't be in your past tests.");
        (_app.IsTest, _app.IsPast).ShouldBe((true, false));
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(row);
    }

    [Fact]
    public async Task An_unexpected_error_in_one_test_is_its_line_and_the_next_one_goes_on()
    {
        // A result nothing can be made of.
        _run = (number, plan, _, _) => Task.FromResult(
            number == 0 ? FakeSession.Passed(plan) with { Steps = [new TestStep(null!, null)] } : FakeSession.Passed(plan));

        var row = await RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));

        row.Rows.Select(r => r.Ending).ShouldBe([Ending.Unfinished, Ending.Passed]);
        row.Rows[0].Details.ShouldStartWith("Word · ");
        row.Rows[0].Details.ShouldContain("Object reference");
        (row.Headline, row.Rows[0].OpenCommand.CanExecute()).ShouldBe(("1 of 2 passed", false));
    }

    [Fact]
    public async Task The_row_ends_also_when_something_goes_wrong_after_the_last_test()
    {
        _vera.Notifying = () => throw new InvalidOperationException("No notifications.");
        var running = _app.RunRowAsync([Keep("One", "click 1")]);
        var ended = _sessions.Count;

        await Should.ThrowAsync<InvalidOperationException>(() => running);

        (_app.CanCloseNow, _vera.Esc).ShouldBe((true, null));
        ended.ShouldBe(1);
    }

    // Those that didn't run aren't on the page, so nothing may look as if all went well.
    [Fact]
    public async Task A_row_that_an_error_ended_early_never_reads_passed()
    {
        await Should.ThrowAsync<NullReferenceException>(() => _app.RunRowAsync([Keep("One", "click 1"), null!, Keep("Three", "click 3")]));

        var row = _app.Page.ShouldBeOfType<SeriesViewModel>();
        row.Rows.ShouldHaveSingleItem().Ending.ShouldBe(Ending.Passed);
        (row.Headline, row.Ending).ShouldBe(("1 of 3 passed", Ending.Unfinished));
    }

    [Fact]
    public async Task The_report_of_a_row_that_an_error_ended_early_names_the_rest_as_not_run()
    {
        // An Id no file can have: the row ends at this test.
        SavedTest[] tests = [Keep("One", "click 1"), Keep("Two", "click 2") with { Id = "\0" }, Keep("Three", "click 3")];
        await Should.ThrowAsync<ArgumentException>(() => _app.RunRowAsync(tests));
        var path = Path.Combine(Directory.CreateDirectory(_vera.FolderPath).FullName, "row.html");
        _app.PickReportFile = _ => Task.FromResult<string?>(path);

        await _app.Page.ShouldBeOfType<SeriesViewModel>().Report.SaveCommand.RunAsync();

        var report = await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken);
        report.ShouldContain("1 of 3 passed");
        report.Split("VERA stopped before this test.").Length.ShouldBe(3);
    }

    // Else every Save after opening it from the row makes one more copy.
    [Fact]
    public async Task A_run_that_couldnt_be_kept_and_was_saved_from_its_page_stays_saved()
    {
        var one = Keep("One", "click 1", "click 2");
        _run = (_, plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with
        {
            Steps = [new TestStep(plan.Steps[0], null) { Replaced = true }, new TestStep(plan.Steps[1], null)],
        });
        await BlockPastAsync();
        var row = await RunAsync(one);
        await row.Rows[0].OpenCommand.RunAsync();
        var saving = _app.Page.ShouldBeOfType<ResultViewModel>().SaveCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Name = "Shorter";
        _app.Question.Close(Reply.Yes);
        await saving;

        await _app.TestCommand.RunAsync();
        await row.Rows[0].OpenCommand.RunAsync();
        var again = _app.Page.ShouldBeOfType<ResultViewModel>();
        var second = again.SaveCommand.RunAsync();

        _app.HasQuestion.ShouldBeFalse();
        await second;
        (again.SavedNote, _vera.Saved.List().Count(t => !t.IsDraft)).ShouldBe(("Saved.", 2));
    }

    // Else a long row keeps every page, and they all hear of a stop.
    [Fact]
    public async Task A_test_that_is_over_doesnt_hear_of_a_stop()
    {
        _run = async (number, plan, _, ct) => number == 0 ? FakeSession.Passed(plan) : await UntilStoppedAsync(plan, ct);
        RunViewModel? first = null;
        _app.PropertyChanged += (_, _) => first ??= _app.Page as RunViewModel;
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);
        List<string?> raised = [];
        first.ShouldNotBeNull().PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Stop("Stop");
        await running;

        raised.ShouldBeEmpty();
    }

    // The tester may have dragged it out of the way.
    [Theory]
    [InlineData("Word", true)]
    [InlineData("opera.exe", false)]
    public Task The_floating_window_moves_only_for_another_app_window(string secondApp, bool stays) => WithWindow(async _ =>
    {
        var end = new TaskCompletionSource();
        _run = async (number, plan, _, ct) =>
        {
            if (number == 0)
            {
                await end.Task;
                return FakeSession.Passed(plan);
            }

            return await UntilStoppedAsync(plan, ct);
        };
        var running = RunAsync(Keep("One", "click 1"), _vera.Saved.Save(Keep("Two", "click 2") with { App = secondApp }));
        await FlowTests.Until(() => _sessions.Count == 1 && _sessions[0].Plans.Count == 1);
        var floating = _screen.Window.ShouldBeOfType<FloatingWindow>();
        var dragged = new Avalonia.PixelPoint(7, 9);
        floating.Position.ShouldNotBe(dragged);
        floating.Position = dragged;

        end.SetResult();
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);
        Dispatcher.UIThread.RunJobs();

        (floating.Position == dragged).ShouldBe(stays);
        Stop("Stop");
        await running;
    });

    [Fact]
    public async Task The_result_of_one_opens_and_Test_leads_back_to_the_row()
    {
        var row = await RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));
        (_app.IsTest, _app.HasMenu).ShouldBe((true, true));

        await row.Rows[1].OpenCommand.RunAsync();
        var result = _app.Page.ShouldBeOfType<ResultViewModel>();
        (result.Name, result.IsPast, _app.IsPast).ShouldBe(("Two's task", true, true));
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(row);
        await _app.SettingsCommand.RunAsync();
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(row);

        // From there, as from a result, to a new test.
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeOfType<PickAppViewModel>();
        _app.HasQuestion.ShouldBeFalse();
    }

    [Fact]
    public async Task Run_again_runs_the_same_tests()
    {
        var (one, two) = (Keep("One", "click 1"), Keep("Two", "click 2"));
        _vera.Running.Remove(FakeVera.Word);
        var row = await RunAsync(one, two);
        row.Headline.ShouldBe("0 of 2 passed");
        _vera.Running.Add(FakeVera.Word);

        await row.RunAgainCommand.RunAsync();

        var again = _app.Page.ShouldBeOfType<SeriesViewModel>();
        again.ShouldNotBeSameAs(row);
        again.Rows.Select(r => (r.Name, r.Ending)).ShouldBe([("One", Ending.Passed), ("Two", Ending.Passed)]);
    }

    [Theory]
    [InlineData(Reply.Stay)]
    [InlineData(Reply.No)]
    [InlineData(Reply.Yes)]
    public async Task The_test_being_made_is_asked_about_first(Reply reply)
    {
        Keep("One", "click 1");
        await _app.WriteTestAsync(FakeVera.Word);
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text = "Insert a circle";
        var page = await OpenAsync();
        _app.KeepDraft();
        page.Rows.ShouldHaveSingleItem().IsPicked = true;
        var before = _sessions.Count;

        var running = page.RunCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Text.ShouldBe("“Insert a circle” isn't saved. Save it before you leave it?");
        _sessions.Count.ShouldBe(before);
        _app.Question.Close(reply);
        await running;

        if (reply == Reply.Stay)
        {
            (_app.Page, page.RunText, _sessions.Count).ShouldBe((page, "Run 1 test", before));
            await _app.TestCommand.RunAsync();
            _app.Page.ShouldBeSameAs(write);
            _app.Keeper.IsUnsaved(write.Snapshot()).ShouldBeTrue();
            return;
        }

        _app.Page.ShouldBeOfType<SeriesViewModel>().Headline.ShouldBe("1 of 1 passed");
        _app.CanCloseNow.ShouldBeTrue();
        _vera.Saved.List().Select(t => (t.Name, t.IsDraft)).ShouldBe(reply == Reply.Yes ? [("Insert a circle", false), ("One", false)] : [("One", false)]);
    }

    // The saved test that was opened before isn't the one that runs.
    [Fact]
    public async Task The_runs_of_a_row_belong_to_their_own_tests()
    {
        var (one, two) = (Keep("One", "click 1"), Keep("Two", "click 2"));
        (await SavedOpener.OpenAsync(_app, one)).ShouldBeNull();
        _app.Keeper.SavedId.ShouldBe(one.Id);

        await RunAsync(two);

        _vera.Past.List().ShouldHaveSingleItem().SavedId.ShouldBe(two.Id);
        _app.Keeper.SavedId.ShouldBe(one.Id);
    }

    // It is only in its draft.
    [Fact]
    public async Task A_run_before_that_couldnt_be_kept_stays_in_its_draft()
    {
        var one = Keep("One", "click 1");
        await BlockPastAsync();
        await _app.WriteTestAsync(FakeVera.Word);
        await FlowTests.RunToEndAsync(_app, () => _app.RunTest(_vera.Session, "Insert a circle", new TestPlan(FakeSession.Steps("click Circle"), false, false)));

        await RunAsync(one);
        _app.KeepDraft();

        _vera.Saved.List().Where(t => t.IsDraft).ShouldHaveSingleItem().What.ShouldBe("Insert a circle");
    }

    [Fact]
    public Task The_floating_window_shows_the_second_test() => WithWindow(async window =>
    {
        TaskCompletionSource[] ends = [new(), new()];
        _run = async (number, plan, _, _) =>
        {
            await ends[number].Task;
            return FakeSession.Passed(plan);
        };
        var opens = HoldOpening(2);
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));
        await FlowTests.Until(() => _sessions.Count == 1 && _sessions[0].Plans.Count == 1);
        var floating = _screen.Window.ShouldBeOfType<FloatingWindow>();
        Shown(floating).ShouldBe(["One's task", "Test 1 of 2"], ignoreOrder: true);

        // Between the two it stays, and VERA's own window doesn't come back.
        ends[0].SetResult();
        await FlowTests.Until(() => _vera.Opened == 2);
        Dispatcher.UIThread.RunJobs();
        (_screen.Window, floating.IsVisible, window.IsVisible).ShouldBe((floating, true, false));
        opens.SetResult();
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);
        (_screen.Window, floating.IsVisible, window.IsVisible).ShouldBe((floating, true, false));
        Shown(floating).ShouldBe(["Two's task", "Test 2 of 2"], ignoreOrder: true);

        List<bool> isOver = [];
        _vera.Notifying = () => isOver.Add(_screen.Window is null && window.IsVisible);
        ends[1].SetResult();
        await running;
        (_screen.Window, floating.IsVisible, window.IsVisible).ShouldBe((null, false, true));
        isOver.ShouldBe([true]);

        static List<string> Shown(FloatingWindow window)
        {
            Dispatcher.UIThread.RunJobs();
            return [.. Texts(window).Where(t => t.EndsWith("task", StringComparison.Ordinal) || t.StartsWith("Test ", StringComparison.Ordinal))];
        }
    });

    // The view is the same one, and the test before was scrolled down to its last step.
    [Fact]
    public Task The_second_test_shows_from_its_top() => WithWindow(async window =>
    {
        _vera.Settings = _vera.Settings with { ShowDetails = true };
        var end = new TaskCompletionSource();
        _run = async (number, plan, screen, _) =>
        {
            if (number == 0)
            {
                screen.Activity(new StepActivity(plan.Steps.Count, plan.Steps[^1], StepPhase.Acting));
                await end.Task;
                return FakeSession.Passed(plan);
            }

            return await new TaskCompletionSource<TestResult>().Task;
        };
        string[] steps = [.. Enumerable.Range(1, 60).Select(i => $"click {i}")];
        _ = RunAsync(Keep("One", steps), Keep("Two", steps));
        await FlowTests.Until(() => _app.Page is RunViewModel { Current: not null });
        Dispatcher.UIThread.RunJobs();
        var floating = _screen.Window.ShouldBeOfType<FloatingWindow>();
        Scroller().Offset.Y.ShouldBeGreaterThan(500);

        end.SetResult();
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);
        Dispatcher.UIThread.RunJobs();
        Scroller().Offset.Y.ShouldBe(0);

        ScrollViewer Scroller() => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(floating).OfType<ScrollViewer>().Single(s => s.Name == "Page");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_X_of_the_floating_window_stops_the_whole_row(bool isBetween) => WithWindow(async window =>
    {
        var opens = isBetween ? HoldOpening(2) : null;
        _run = async (number, plan, _, ct) => isBetween ? FakeSession.Passed(plan) : await UntilStoppedAsync(plan, ct);
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));
        await FlowTests.Until(() => isBetween ? _vera.Opened == 2 : _sessions.Count == 1 && _sessions[0].Plans.Count == 1);

        Ui.CloseCore(_screen.Window.ShouldBeOfType<FloatingWindow>(), WindowCloseReason.WindowClosing, isProgrammatic: false, ignoreCancel: false);
        await AnswerAsync("Stop the tests?", Reply.Yes);
        opens?.SetResult();
        var row = await running;

        row.Rows.Select(r => r.Details).ShouldBe([isBetween ? "Word · Passed" : "Word · You stopped the test", StoppedByTester]);
        _sessions.Sum(s => s.Plans.Count).ShouldBe(1);
        window.IsVisible.ShouldBeTrue();
    });

    [Theory]
    [InlineData("before the first")]
    [InlineData("during the first")]
    [InlineData("between two")]
    public Task Closing_VERA_stops_the_whole_row(string when) => WithWindow(async window =>
    {
        _run = async (_, plan, _, ct) => when == "during the first" ? await UntilStoppedAsync(plan, ct) : FakeSession.Passed(plan);

        // Given up for the row, so nobody asks about it again.
        await _app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)_app.Page!).Text = "Insert a circle";
        _sessions.Clear();
        var opens = when switch { "before the first" => HoldOpening(1), "between two" => HoldOpening(2), _ => null };
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));
        await AnswerAsync(Leaving, Reply.No);
        await FlowTests.Until(() => when switch
        {
            "before the first" => _vera.Opened == 2,
            "between two" => _vera.Opened == 3,
            _ => _sessions.Count == 1 && _sessions[0].Plans.Count == 1,
        });

        _app.CanCloseNow.ShouldBeFalse();
        window.Close();
        _isClosed.ShouldBeFalse();
        await AnswerAsync(Closing, Reply.Yes);
        opens?.SetResult();
        await FlowTests.Until(() => _isClosed);
        await running;

        _app.HasQuestion.ShouldBeFalse();
        _sessions.Sum(s => s.Plans.Count).ShouldBe(when == "before the first" ? 0 : 1);
        _vera.Past.List().Select(t => t.StoppedByTester).ShouldBe(when switch { "before the first" => [], "between two" => [false], _ => [true] });
        _vera.Saved.List().ShouldAllBe(t => !t.IsDraft);
        (_screen.Window, _vera.Notified.Count).ShouldBe((null, 0));
    });

    // The question is about the row, so it doesn't go away with the test that was on when it came.
    [Fact]
    public Task Keep_going_keeps_the_row() => WithWindow(async window =>
    {
        TaskCompletionSource[] ends = [new(), new(), new()];
        _run = async (number, plan, _, _) =>
        {
            await ends[number].Task;
            return FakeSession.Passed(plan);
        };
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"), Keep("Three", "click 3"));
        window.Close();
        var question = _app.Question.ShouldNotBeNull();
        ends[0].SetResult();
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);
        _app.Question.ShouldBeSameAs(question);
        await AnswerAsync(Closing, Reply.No);
        _app.Page.ShouldBeOfType<RunViewModel>().IsStopping.ShouldBeFalse();

        // Asked again, and nobody answers until all of them are done.
        window.Close();
        _app.HasQuestion.ShouldBeTrue();
        ends[1].SetResult();
        ends[2].SetResult();
        (await running).Headline.ShouldBe("3 of 3 passed");
        await FlowTests.Until(() => !_app.HasQuestion);
        Dispatcher.UIThread.RunJobs();
        (_isClosed, window.IsVisible).ShouldBe((false, true));
    });

    // Said yes to under the second test, it is the second one that stops.
    [Fact]
    public Task An_answer_stops_the_test_that_is_on_by_then() => WithWindow(async window =>
    {
        var end = new TaskCompletionSource();
        _run = async (number, plan, _, ct) =>
        {
            if (number == 0)
            {
                await end.Task;
                return FakeSession.Passed(plan);
            }

            return await UntilStoppedAsync(plan, ct);
        };
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"), Keep("Three", "click 3"));
        window.Close();
        end.SetResult();
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);
        await AnswerAsync(Closing, Reply.Yes);
        await FlowTests.Until(() => _isClosed);

        (await running).Rows.Select(r => r.Ending).ShouldBe([Ending.Passed, Ending.Stopped, null]);
        Past("Two").Talk!.Select(l => l.Text).ShouldContain("Stop.");
        Past("One").Talk!.Select(l => l.Text).ShouldNotContain("Stop.");
    });

    // Nobody can be asked then.
    [Fact]
    public Task When_the_computer_shuts_down_between_two_tests_the_next_one_doesnt_start() => WithWindow(async window =>
    {
        var opens = HoldOpening(2);
        var running = RunAsync(Keep("One", "click 1"), Keep("Two", "click 2"));
        await FlowTests.Until(() => _vera.Opened == 2);

        Ui.CloseCore(window, WindowCloseReason.OSShutdown, isProgrammatic: false, ignoreCancel: false);
        _isClosed.ShouldBeTrue();
        opens.SetResult();
        await running;

        _sessions.Sum(s => s.Plans.Count).ShouldBe(1);
        _screen.Window.ShouldBeNull();
        _vera.Notified.ShouldBeEmpty();
    });

    // Its result is only on the row's page, and the tester has to be able to read it.
    [Fact]
    public Task A_run_of_the_row_that_couldnt_be_kept_keeps_VERA_open() => WithWindow(async window =>
    {
        var (one, two) = (Keep("One", "click 1"), Keep("Two", "click 2"));
        await BlockPastAsync();
        _run = (_, plan, _, ct) => UntilStoppedAsync(plan, ct);
        var running = RunAsync(one, two);

        window.Close();
        await AnswerAsync(Closing, Reply.Yes);
        var row = await running;
        Dispatcher.UIThread.RunJobs();

        (_isClosed, _app.Page).ShouldBe((false, row));
        row.Rows[0].Details.ShouldContain("couldn't be saved");
        window.Close();
        _isClosed.ShouldBeTrue();
    });

    // No page says anything yet, so there is nothing to stay open for.
    [Fact]
    public Task A_test_that_doesnt_answer_the_stop_doesnt_keep_VERA_open_for_a_run_before_it() => WithWindow(async window =>
    {
        var (one, two) = (Keep("One", "click 1"), Keep("Two", "click 2"));
        await BlockPastAsync();
        _run = (number, plan, _, _) => number == 0 ? Task.FromResult(FakeSession.Passed(plan)) : new TaskCompletionSource<TestResult>().Task;
        _app.TimeToStop = TimeSpan.FromMilliseconds(50);
        _ = RunAsync(one, two);
        await FlowTests.Until(() => _sessions.Count == 2 && _sessions[1].Plans.Count == 1);

        window.Close();
        await AnswerAsync(Closing, Reply.Yes);

        await FlowTests.Until(() => _isClosed);
    });

    private Task WithWindow(Func<MainWindow, Task> test) => Ui.RunAsync(async () =>
    {
        var window = new MainWindow(_app, _ => null, _screen);
        window.Closed += (_, _) => _isClosed = true;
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

    private static List<string> Texts(Control inside) =>
        [.. Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(inside).OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];

    private async Task<SavedTestsViewModel> OpenAsync()
    {
        if (_app.Page is null)
        {
            _app.PickApp();
        }

        await _app.SavedCommand.RunAsync();
        return _app.Page.ShouldBeOfType<SavedTestsViewModel>();
    }

    private async Task<SeriesViewModel> RunAsync(params SavedTest[] tests)
    {
        await _app.RunRowAsync(tests);
        return _app.Page.ShouldBeOfType<SeriesViewModel>();
    }

    /// <summary>A saved test, listed after those kept before.</summary>
    private SavedTest Keep(string name, params string[] steps) =>
        _vera.Saved.Save(new SavedTest(name, "Word", DateTimeOffset.Now.AddMinutes(-1 - _vera.Saved.List().Count), $"{name}'s task") { Steps = steps });

    private PastTest Past(string title) => _vera.Past.List().Single(t => t.Title == title);

    private async Task RenameAsync(SavedRow row, string name)
    {
        var renaming = row.RenameCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Name = name;
        _app.Question.Close(Reply.Yes);
        await renaming;
    }

    /// <summary>Holds back the app that is opened as this one, until the result is set.</summary>
    private TaskCompletionSource HoldOpening(int number)
    {
        var opens = new TaskCompletionSource();
        var before = _vera.Opened;
        _vera.Opening = () => _vera.Opened == before + number ? opens.Task : Task.CompletedTask;
        return opens;
    }

    private void Stop(string how)
    {
        if (how == "Esc")
        {
            _vera.Esc.ShouldNotBeNull()();
        }
        else
        {
            _app.Page.ShouldBeOfType<RunViewModel>().StopCommand.Execute();
        }
    }

    private static async Task<TestResult> UntilStoppedAsync(TestPlan plan, CancellationToken ct)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var stop = ct.Register(() => stopped.TrySetResult());
        await stopped.Task;
        return FakeSession.Passed(plan) with { Verdict = Verdict.Inconclusive, StoppedByTester = true };
    }

    /// <summary>Nothing can be written to the past tests, as on a full disk.</summary>
    private Task BlockPastAsync()
    {
        Directory.CreateDirectory(_vera.FolderPath);
        return File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "tests"), "", TestContext.Current.CancellationToken);
    }

    private async Task AnswerAsync(string text, Reply reply)
    {
        await FlowTests.Until(() => _app.HasQuestion);
        var question = _app.Question.ShouldNotBeNull();
        question.Text.ShouldBe(text);
        question.Close(reply);
        await FlowTests.Until(() => _app.Question != question);
    }
}
