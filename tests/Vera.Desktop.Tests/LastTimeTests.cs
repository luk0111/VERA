using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>The line on a result that says how the same test went the time before.</summary>
public sealed class LastTimeTests : IDisposable
{
    private const string Text = "Insert a rectangle";

    private static readonly DateTimeOffset Now = DateTimeOffset.Now;

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public LastTimeTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    // "passed", "unfinished", or the step it stops at: "3" for a check that didn't hold, "3!" for a step that couldn't be done.
    [Theory]
    [InlineData("passed", "3", "Last time ({0}) it passed. Now it stops at step 3.")]
    [InlineData("passed", "2!", "Last time ({0}) it passed. Now it stops at step 2.")]
    [InlineData("3", "passed", "Last time ({0}) it stopped at step 3. Now it passes.")]
    [InlineData("passed", "passed", "Same as last time ({0}).")]
    [InlineData("3", "3", "Same as last time ({0}).")]
    [InlineData("3!", "3!", "Same as last time ({0}).")]
    [InlineData("2", "4", "Last time ({0}) it stopped at step 2. Now it stops at step 4.")]
    [InlineData("3!", "3", "Same step as last time ({0}), but for another reason.")]
    [InlineData("3", "3!", "Same step as last time ({0}), but for another reason.")]
    [InlineData("passed", "unfinished", "Last time ({0}) it passed. Now it doesn't finish.")]
    [InlineData("unfinished", "passed", "Last time ({0}) it didn't finish. Now it passes.")]
    [InlineData("unfinished", "2", "Last time ({0}) it didn't finish. Now it stops at step 2.")]
    [InlineData("2", "unfinished", "Last time ({0}) it stopped at step 2. Now it doesn't finish.")]
    [InlineData("unfinished", "unfinished", "Same as last time ({0}).")]
    public void It_says_how_it_went_then_and_now(string then, string now, string said)
    {
        var before = Went(then, Now.AddDays(-1));

        LastTime.Say(Went(now, Now), before).ShouldBe(string.Format(null, said, Words.When(before.When)));
    }

    [Theory]
    [InlineData("click a|click b", "click a|click c", true)]
    [InlineData("click a|click b", "click a|click b|click c", true)]
    [InlineData("click a|click b", "click b|click a", true)]
    [InlineData("click a|click b", "click a|click b", false)]
    public void Steps_that_differ_are_said(string then, string now, bool changed)
    {
        var said = LastTime.Say(Ran(steps: Steps(now)), Ran(Now.AddDays(-1), steps: Steps(then)));

        said.EndsWith("). The steps have changed since.", StringComparison.Ordinal).ShouldBe(changed);
    }

    // The steps another way took the place of aren't the test's steps; the page still counts them.
    [Fact]
    public void A_replaced_step_counts_on_the_page_but_is_not_a_step_of_the_test()
    {
        PastStep[] went = [new("click a", "Done", null, null), new("click b", "NotDone", null, null) { Replaced = true }, new("click c", "CheckFailed", null, null)];
        var now = Ran(verdict: "Failed", steps: went);
        var before = Ran(Now.AddDays(-1), steps: [new("click a", "Done", null, null), new("click c", "Done", null, null)]);

        LastTime.Say(now, before).ShouldBe($"Last time ({Words.When(before.When)}) it passed. Now it stops at step 3.");
    }

    // "b*" is a step VERA replaced: what comes after it is VERA's other way, not the tester's steps.
    [Theory]
    [InlineData("a|b|c", "a|b*|x|y", false)]
    [InlineData("a|b|c", "a|b*|x", false)]
    [InlineData("a|b", "a|b*|x|y", false)]
    [InlineData("a|b*|x", "a|b*|y|z", false)]
    [InlineData("a|b*|x|c", "a|x|c", false)]
    [InlineData("a|b|c", "a|z*|x", true)]
    [InlineData("a", "a|b*|x", true)]
    public void A_way_VERA_took_by_itself_is_no_change(string one, string other, bool changed)
    {
        foreach (var (then, now) in new[] { (one, other), (other, one) })
        {
            var said = LastTime.Say(Ran(steps: Way(now)), Ran(Now.AddDays(-1), steps: Way(then)));

            said.EndsWith("The steps have changed since.", StringComparison.Ordinal).ShouldBe(changed, $"{then} then {now}");
        }
    }

    // VERA writes the later steps as it goes, so a run that ended early has only the first ones.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Steps_not_written_yet_are_not_a_change(bool isNow)
    {
        var whole = Ran(steps: Steps("click a|click b"));
        var early = Ran(Now.AddDays(-1), "Failed", steps: [new("click a", "CheckFailed", null, null)]) with { Unfinished = true };
        var said = isNow ? LastTime.Say(early, whole) : LastTime.Say(whole, early);

        said.ShouldNotContain("changed");
    }

    [Fact]
    public void The_latest_older_one_of_the_same_task_and_app()
    {
        var now = Ran(Now);
        PastTest[] past =
        [
            Ran(Now.AddHours(1)), now, Ran(Now.AddHours(-1), name: "Insert a circle"), Ran(Now.AddHours(-1), app: "opera.exe"),
            Ran(Now.AddHours(-2), stopped: true), Ran(Now.AddHours(-3)), Ran(Now.AddHours(-4)),
        ];

        LastTime.Find(now, past).ShouldBe(past[5]);
    }

    [Fact]
    public void A_renamed_saved_test_is_still_the_same_one()
    {
        var before = Ran(Now.AddHours(-1), name: "Insert a box") with { SavedId = "a", Title = "Box" };

        LastTime.Find(Ran(Now) with { SavedId = "a" }, [before]).ShouldBe(before);
    }

    [Fact]
    public void Another_saved_test_of_the_same_task_is_another_one() =>
        LastTime.Find(Ran(Now) with { SavedId = "a" }, [Ran(Now.AddHours(-1)) with { SavedId = "b" }]).ShouldBeNull();

    [Theory]
    [InlineData("a", null)]
    [InlineData(null, "a")]
    public void With_one_of_them_unsaved_the_task_and_app_tell(string? now, string? then)
    {
        var before = Ran(Now.AddHours(-1)) with { SavedId = then };

        LastTime.Find(Ran(Now) with { SavedId = now }, [before]).ShouldBe(before);
    }

    [Fact]
    public void One_from_the_same_second_counts_only_when_it_is_older()
    {
        var second = new DateTimeOffset(2026, 12, 22, 9, 12, 30, TimeSpan.Zero);
        var older = Ran(second.AddMilliseconds(100));

        LastTime.Find(Ran(second.AddMilliseconds(500)), [Ran(second.AddMilliseconds(900)), older]).ShouldBe(older);
        LastTime.Find(Ran(second), [Ran(second)]).ShouldBeNull();
    }

    [Fact]
    public async Task A_run_is_compared_with_the_one_before()
    {
        var before = Save(Ran(Now.AddDays(-1)));

        var page = await RunAsync();

        page.Before.ShouldBe($"Last time ({Words.When(before.When)}) it passed. Now it stops at step 2. The steps have changed since.");
    }

    [Fact]
    public async Task A_test_the_tester_stopped_has_no_line()
    {
        Save(Ran(Now.AddDays(-1)));

        var page = await ShowAsync(Ran(stopped: true, verdict: "Inconclusive"));

        page.Before.ShouldBeNull();
    }

    [Fact]
    public async Task The_first_time_has_no_line() => (await ShowAsync(Save(Ran()))).Before.ShouldBeNull();

    [Fact]
    public async Task An_old_result_is_compared_with_the_one_before_it()
    {
        Save(Ran(Now.AddDays(-3), "Failed", steps: [new("click a", "CheckFailed", null, null)]));
        var middle = Save(Ran(Now.AddDays(-2), steps: Steps("click a")));
        Save(Ran(Now.AddDays(-1), steps: Steps("click a")));

        var page = await ShowAsync(middle);

        page.Before!.ShouldContain("it stopped at step 1. Now it passes.");
    }

    [Fact]
    public async Task See_it_opens_that_result_as_from_the_past_tests()
    {
        Save(Ran(Now.AddDays(-2)));
        var run = await RunAsync();

        await run.SeeBeforeCommand.RunAsync();

        var old = _app.Page.ShouldBeOfType<ResultViewModel>();
        (old.IsPast, old.Ending, _app.IsPast, _app.HasQuestion).ShouldBe((true, Ending.Passed, true, false));
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(run);
    }

    [Fact]
    public async Task One_deleted_before_See_it_is_said()
    {
        var before = Save(Ran(Now.AddDays(-1)));
        var page = await ShowAsync(Save(Ran()));
        _vera.Past.Delete(before);

        await page.SeeBeforeCommand.RunAsync();

        (_app.Page, page.Notice, page.Before).ShouldBe((page, "That test was deleted meanwhile.", null));
    }

    [Fact]
    public async Task The_past_tests_are_read_once()
    {
        Save(Ran(Now.AddDays(-1)));
        var page = await ShowAsync(Save(Ran()));
        var read = page.Comparing;

        await _app.SettingsCommand.RunAsync();
        _app.Show(page);

        page.Comparing.ShouldBeSameAs(read);
    }

    [Fact]
    public async Task A_page_left_while_reading_gets_no_line()
    {
        Save(Ran(Now.AddDays(-1)));
        var posted = new List<Action>();
        var app = new AppViewModel(_vera, _app.Theme, a => posted.Add(a));
        var page = new ResultViewModel(app, Ran(), session: null);
        app.Show(page);
        await page.Comparing;

        app.Show(new HomeViewModel(app));
        posted.ForEach(a => a());
        page.Before.ShouldBeNull();

        posted.Clear();
        app.Show(page);
        await page.Comparing;
        posted.ForEach(a => a());

        page.Before.ShouldNotBeNull();
    }

    // Windows doesn't delete the folder of a test while a file in it is open.
    [Fact]
    public async Task Nothing_is_read_any_more_when_a_run_is_over()
    {
        SaveLong();

        await RunAsync();

        ((ResultViewModel)_app.Page!).Reading.IsCompleted.ShouldBeTrue();
    }

    // Also for a test that ends on a result, or left one, without waiting.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_made_up_VERA_goes_only_when_nothing_is_read_any_more(bool isLeft)
    {
        SaveLong();
        var page = new ResultViewModel(_app, Save(Ran()), session: null);
        _app.Show(page);
        var reading = page.Reading;
        reading.IsCompleted.ShouldBeFalse();
        if (isLeft)
        {
            _app.Show(new HomeViewModel(_app));
        }

        _vera.Dispose();

        reading.IsCompleted.ShouldBeTrue();
    }

    private static PastStep[] Steps(string texts) => [.. texts.Split('|').Select(t => new PastStep(t, "Done", null, null))];

    private static PastStep[] Way(string texts) =>
        [.. Steps(texts).Select(s => s.Text.EndsWith('*') ? s with { Text = s.Text[..^1], Outcome = "NotDone", Replaced = true } : s)];

    private static PastTest Ran(
        DateTimeOffset? when = null, string verdict = "Passed", bool stopped = false, string name = Text, string app = "Word", PastStep[]? steps = null) =>
        new(name, app, when ?? Now, verdict, steps ?? Steps("click Insert"), true, stopped);

    private static PastTest Went(string how, DateTimeOffset when)
    {
        var at = int.TryParse(how.TrimEnd('!'), out var number) ? number : 0;
        var outcome = how.EndsWith('!') ? StepOutcome.NotDone : StepOutcome.CheckFailed;
        PastStep[] steps = [.. Enumerable.Range(1, 4).Select(i => new PastStep(
            $"click {i}", at == 0 || i < at ? "Done" : i == at ? outcome.ToString() : null, null, null))];
        return Ran(when, how == "passed" ? "Passed" : how.EndsWith('!') || at == 0 ? "Inconclusive" : "Failed", steps: steps);
    }

    private PastTest Save(PastTest test) => _vera.Past.Save(test);

    /// <summary>One so long that reading it takes a while.</summary>
    private void SaveLong() => Save(Ran(Now.AddDays(-1)) with { Problem = new string('a', 30_000_000) });

    private async Task<ResultViewModel> ShowAsync(PastTest test)
    {
        await _app.StartAsync();
        var page = new ResultViewModel(_app, test, session: null);
        _app.Show(page);
        await page.Comparing;
        return page;
    }

    private async Task<ResultViewModel> RunAsync()
    {
        var plan = new TestPlan(FakeSession.Steps("click Insert", "expect the rectangle"), LookAgain: false, ProposedByVera: true);
        _vera.Session.Run = (p, _, _) => Task.FromResult(FakeSession.Passed(p) with
        {
            Verdict = Verdict.Failed,
            Steps = [.. FakeSession.Passed(p).Steps.Select((s, i) => i == 1 ? s with { Result = s.Result! with { Outcome = StepOutcome.CheckFailed } } : s)],
        });
        await _app.StartAsync();
        await FlowTests.RunToEndAsync(_app, () => _app.RunTest(_vera.Session, Text, plan));
        return _app.Page.ShouldBeOfType<ResultViewModel>();
    }
}
