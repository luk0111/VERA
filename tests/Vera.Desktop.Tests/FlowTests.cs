using System.ComponentModel;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>The way through the window, screen by screen, with a made-up VERA.</summary>
public sealed class FlowTests : IDisposable
{
    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public FlowTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    // The window has no such menu: the help is right above the message.
    [Theory]
    [InlineData("There is no Gemini API key yet. Add it in Settings → Connect your API key.", "There is no Gemini API key yet.")]
    [InlineData("Gemini rejected the API key. Connect a valid key in Settings → Connect your API key.", "Gemini rejected the API key.")]
    [InlineData("Could not reach Gemini. Check your connection.", "Could not reach Gemini. Check your connection.")]
    public async Task A_key_problem_never_names_the_terminal_apps_menu(string message, string shown)
    {
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unauthorized, message);
        var model = new ModelViewModel(_vera);

        await model.CheckAsync();

        model.Status.ShouldBe(shown);
    }

    [Fact]
    public async Task A_ready_VERA_opens_on_the_front_page_and_starts_with_the_apps()
    {
        await _app.StartAsync();

        var home = _app.Page.ShouldBeOfType<HomeViewModel>();
        (_app.HasMenu, _app.HasTopBar).ShouldBe((false, false));
        await home.StartCommand.RunAsync();
        var page = _app.Page.ShouldBeOfType<PickAppViewModel>();
        page.Apps.Select(a => a.Name).ShouldBe(["Opera", "Word"]);
    }

    [Fact]
    public async Task A_missing_key_opens_the_setup_until_it_works()
    {
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unauthorized, "Add your Gemini key.");

        await _app.StartAsync();

        var setup = _app.Page.ShouldBeOfType<SetupViewModel>();
        setup.Model.Status.ShouldBe("Add your Gemini key.");
        setup.StartCommand.CanExecute().ShouldBeFalse();

        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Connected, "");
        setup.Model.Key = " made-up ";
        await setup.Model.SaveKeyCommand.RunAsync();

        _vera.SavedKey.ShouldBe("made-up");
        setup.Model.Key.ShouldBe("");
        await setup.StartCommand.RunAsync();
        _app.Page.ShouldBeOfType<PickAppViewModel>();
    }

    [Fact]
    public async Task Only_needed_permissions_hold_the_tester_back()
    {
        _vera.Missing.Add(new PermissionInfo("Input Monitoring", "", Needed: false, Allowed: false, () => { }));
        await _app.StartAsync();
        _app.Page.ShouldBeOfType<HomeViewModel>();

        _vera.Missing.Add(new PermissionInfo("Accessibility", "", Needed: true, Allowed: false, () => { }));
        await _app.StartAsync();
        _app.Page.ShouldBeOfType<SetupViewModel>().NeedsRestart.ShouldBeTrue();
        ((SetupViewModel)_app.Page!).RestartHelp.ShouldContain("Terminal");
        _vera.IsOwnApp = true;
        ((SetupViewModel)_app.Page!).RestartHelp.ShouldStartWith("Turn on VERA in the list");
    }

    [Fact]
    public async Task A_permission_turned_on_meanwhile_is_noticed()
    {
        _vera.IsOwnApp = true;
        _vera.Missing.Add(new PermissionInfo("Accessibility", "", Needed: true, Allowed: false, () => { }));
        await _app.StartAsync();
        var setup = (SetupViewModel)_app.Page!;
        setup.CanRestart.ShouldBeTrue();
        await setup.RestartCommand.RunAsync();
        _vera.Restarted.ShouldBeTrue();
        var rows = setup.Permissions;

        setup.Tick();
        setup.Permissions.ShouldBeSameAs(rows); // So a button isn't replaced while it is pressed.
        _vera.Missing[0] = _vera.Missing[0] with { Allowed = true };
        setup.Tick();

        setup.IsReady.ShouldBeTrue();
        setup.CanRestart.ShouldBeFalse();
        setup.StartCommand.CanExecute().ShouldBeTrue();
    }

    [Fact]
    public async Task The_whole_way_from_the_app_to_the_result()
    {
        var write = await WriteAsync();
        write.Question.ShouldBe("What should VERA check in Word?");
        write.Text = " Insert a rectangle ";
        await write.MakeStepsCommand.RunAsync();

        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        _vera.Session.Asked.ShouldBe(["Insert a rectangle"]);
        steps.Steps.Select(s => s.Text).ShouldBe(["click Insert", "expect the rectangle"]);
        steps.Warning.ShouldBeNull();
        await RunAsync(steps);

        var result = _app.Page.ShouldBeOfType<ResultViewModel>();
        result.Headline.ShouldBe("Passed");
        result.Details.ShouldBe("Word did what you expected.");
        _vera.Session.Plans.ShouldHaveSingleItem().ProposedByVera.ShouldBeTrue();

        await result.NewTestCommand.RunAsync();
        await _app.PastCommand.RunAsync();
        var past = _app.Page.ShouldBeOfType<PastTestsViewModel>().Past.ShouldHaveSingleItem();
        past.Name.ShouldBe("Insert a rectangle");
        past.Details.ShouldStartWith("Word · Passed · today");
    }

    [Fact]
    public async Task Nothing_written_says_so()
    {
        var write = await WriteAsync();

        await write.MakeStepsCommand.RunAsync();

        write.Error.ShouldBe("Write what to check first");
        write.Text = "x";
        write.Error.ShouldBeNull();
        _vera.Session.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task An_answer_without_steps_is_shown()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document do you mean?", []));
        var write = await WriteAsync("test it");

        await write.MakeStepsCommand.RunAsync();

        _app.Page.ShouldBe(write);
        write.Answer.ShouldBe("Which document do you mean?");
    }

    [Fact]
    public async Task An_error_while_writing_steps_keeps_the_text()
    {
        _vera.Session.Write = (_, _) => throw new HttpRequestException("no route");
        var write = await WriteAsync("test it");

        await write.MakeStepsCommand.RunAsync();

        write.Error.ShouldBe("Could not reach Gemini. Check your connection and try again.");
        write.Text.ShouldBe("test it");
        write.CanWrite.ShouldBeTrue();
    }

    [Fact]
    public async Task Back_while_VERA_writes_only_stops_that()
    {
        _vera.Session.Write = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new StepProposal("", []);
        };
        var write = await WriteAsync("test it");

        var making = write.MakeStepsCommand.RunAsync();
        write.IsWorking.ShouldBeTrue();
        await write.BackCommand.RunAsync();
        await making;

        _app.Page.ShouldBe(write);
        write.Error.ShouldBeNull();
        _app.HasQuestion.ShouldBeFalse();
        var leaving = write.BackCommand.RunAsync();
        _app.Question!.Close(Reply.No);
        await leaving;
        _app.Page.ShouldBeOfType<PickAppViewModel>();
    }

    [Fact]
    public async Task A_model_on_this_computer_has_nothing_to_cover()
    {
        (await WriteAsync()).Covered.ShouldBe("Passwords, emails, and ID details are covered before the AI sees them");

        _vera.Settings = new UserSettings("local");

        (await WriteAsync()).Covered.ShouldBeNull();
    }

    [Fact]
    public async Task Uncovering_passwords_needs_a_second_yes()
    {
        var write = await WriteAsync();
        var passwords = write.Covers[0];

        passwords.IsTicked = false;
        _app.Question!.Text.ShouldContain("Google will see passwords");
        _vera.Kinds.HasFlag(CoverKinds.PrivateText).ShouldBeTrue();
        await AnswerAsync(false);
        await Until(() => passwords.IsTicked);

        passwords.IsTicked = false;
        await AnswerAsync(true);
        await Until(() => !_vera.Kinds.HasFlag(CoverKinds.PrivateText));
        write.Covered.ShouldBe("Passwords and emails are not covered: the AI sees them");
    }

    // E.g. a box ticked just before the question opened, and saved while it is open.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_change_never_uncovers_passwords_before_the_answer(bool uncover)
    {
        var write = await WriteAsync();
        write.Covers[0].IsTicked = false;

        write.Covers.Single(c => c.Kind == CoverKinds.Photos).IsTicked = true;

        await Until(() => _vera.Kinds.HasFlag(CoverKinds.Photos));
        _vera.Kinds.HasFlag(CoverKinds.PrivateText).ShouldBeTrue();
        write.Covered!.ShouldStartWith("Covered before the AI sees them: private text");

        await AnswerAsync(uncover);
        await Until(() => write.Covers[0].IsTicked != uncover && _vera.Kinds.HasFlag(CoverKinds.PrivateText) != uncover);
        _vera.Kinds.HasFlag(CoverKinds.Photos).ShouldBeTrue();
    }

    [Fact]
    public async Task A_company_rule_keeps_passwords_covered()
    {
        _vera.MayUncover = false;

        var write = await WriteAsync();

        write.Covers[0].CanChange.ShouldBeFalse();
        write.Covers[1].CanChange.ShouldBeTrue();
    }

    [Fact]
    public async Task Other_kinds_change_at_once()
    {
        var write = await WriteAsync();

        write.Covers.Single(c => c.Kind == CoverKinds.Photos).IsTicked = true;

        await Until(() => _vera.Kinds.HasFlag(CoverKinds.Photos));
        _app.HasQuestion.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false, "Chrome shows google.com, so VERA opens wikipedia.org first.")]
    [InlineData(true, null)]
    public async Task Why_VERA_opens_the_site_first_goes_with_its_own_steps(bool changed, string? note)
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("type \"wikipedia.org\" into the address bar", "press enter"), More: true)
        {
            Note = "Chrome shows google.com, so VERA opens wikipedia.org first.",
        });
        var steps = await StepsAsync();
        if (changed)
        {
            steps.Steps[0].Text = "press tab";
        }

        await RunAsync(steps);

        _vera.Session.Plans.ShouldHaveSingleItem().Note.ShouldBe(note);
    }

    [Fact]
    public async Task The_steps_page_says_why_VERA_opens_a_site_first()
    {
        var steps = await SiteFirstAsync();

        steps.Note.ShouldBe(WhyFirst);
        var understood = steps.Understood.ShouldNotBeNull();
        (understood.Site, understood.IsNotOpenYet, understood.SpokenSite).ShouldBe(("wikipedia.org", true, "Where: wikipedia.org, not open yet"));
        _app.Talk.Lines[^1].Text.ShouldBe(
            $"I'll look for cats.\n{WhyFirst}\n1. type \"wikipedia.org\" into the address bar\n2. press enter\nThen I look at the app again and write the next steps.");

        // It ran, so nobody knows any more what is open.
        await RunAsync(steps);
        var result = (ResultViewModel)_app.Page!;
        result.Understood.ShouldNotBeNull();
        (result.Understood.Site, result.Understood.IsNotOpenYet, result.Understood.SpokenSite).ShouldBe(("wikipedia.org", false, "Where: wikipedia.org"));
    }

    // Enter after a site's address only opens the site, whoever wrote it: VERA, the model, or a past test that is run again.
    [Theory]
    [InlineData("Chrome", null, "type \"wikipedia.org\" into the address bar", "press enter")]
    [InlineData("opera.exe", null, "type \"https://en.wikipedia.org/wiki/Cat\" into the URL bar", "press Return")]
    [InlineData("Chrome", null, "click the search box", "type \"wikipedia.org\" into the address bar", "press enter")]
    [InlineData("Chrome", "2", "type \"cats\" into the address bar", "press enter")]
    [InlineData("Chrome", "2", "type \"wikipedia.org\" into the search box", "press enter")]
    [InlineData("Chrome", "3", "type \"wikipedia.org\" into the address bar", "press tab", "press enter")]
    [InlineData("Chrome", "2, 3", "type \"wikipedia.org\" into the address bar", "press delete", "press enter")]
    [InlineData("Chrome", "3", "type \"wikipedia.org\" into the address bar", "press enter", "press enter")]
    [InlineData("Chrome", "1, 2", "type \"https://wikipedia.org/{{secret:page}}\" into the address bar", "press enter")]
    [InlineData("Chrome", "1", "press enter")]
    [InlineData("Word", "2", "type \"wikipedia.org\" into the address bar", "press enter")]
    public void Enter_that_only_opens_a_site_is_not_warned_about(string app, string? named, params string[] lines)
    {
        var steps = new StepsViewModel(_app, new FakeSession(new RunningAppInfo(5, app, "Google")), "cats", new TestPlan(FakeSession.Steps(lines), LookAgain: true, ProposedByVera: true));

        steps.Warning.ShouldBe(named is null ? null : $"Look at step {named}: it may send, change or delete something.");
    }

    // The steps are then all of the test, also those VERA wrote on the way.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_test_the_note_is_there_only_with_the_way_there(bool changed)
    {
        var steps = await SiteFirstAsync();
        _vera.Session.Run = (plan, _, _) => Task.FromResult(
            FakeSession.Passed(plan with { Steps = [.. plan.Steps, .. FakeSession.Steps("click the first result")] }) with { Sheet = plan.Sheet });
        if (changed)
        {
            steps.Steps[1].Text = "press tab";
        }

        await RunAsync(steps);
        await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();

        var again = _app.Page.ShouldBeOfType<StepsViewModel>();
        again.Steps.Count.ShouldBe(3);
        again.Note.ShouldBe(changed ? null : WhyFirst);
        again.Understood!.IsNotOpenYet.ShouldBe(!changed);
        again.Steps[2].Text = "click the second result";
        again.Note.ShouldBe(changed ? null : WhyFirst);
        await RunAsync(again);
        _vera.Session.Plans[^1].Note.ShouldBe(changed ? null : WhyFirst);
    }

    // A saved sheet can hold a text that was masked.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("***.org")]
    [InlineData("{{secret:site}}")]
    public async Task Without_a_site_there_is_no_where(string? site)
    {
        var understood = (await StepsAsync(Sheet with { Site = site })).Understood.ShouldNotBeNull();

        (understood.Site, understood.IsNotOpenYet).ShouldBe((null, false));
    }

    [Fact]
    public async Task A_site_that_is_open_has_no_label()
    {
        var steps = await StepsAsync(Sheet with { Site = "wikipedia.org" });

        steps.Note.ShouldBeNull();
        (steps.Understood!.Site, steps.Understood.IsNotOpenYet, steps.Understood.SpokenSite).ShouldBe(("wikipedia.org", false, "Where: wikipedia.org"));
    }

    [Theory]
    [InlineData("the first is changed")]
    [InlineData("the second is changed")]
    [InlineData("the first is deleted")]
    [InlineData("the second is deleted")]
    [InlineData("a step before them")]
    [InlineData("a step between them")]
    public async Task Changing_the_way_there_drops_the_note(string change)
    {
        var steps = await SiteFirstAsync();
        var raised = new List<string?>();
        steps.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        steps.Understood!.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // A step after them, and other spaces, change nothing about the way there.
        await steps.AddCommand.RunAsync();
        steps.Steps[2].Text = "click the search box";
        steps.Steps[1].Text = " Press enter ";
        steps.Note.ShouldBe(WhyFirst);
        steps.Understood.IsNotOpenYet.ShouldBeTrue();

        string[] now = change switch
        {
            "the first is changed" => ["type \"wikipedia.com\" into the address bar", "press enter", "click the search box"],
            "the second is changed" => ["type \"wikipedia.org\" into the address bar", "press tab", "click the search box"],
            "a step before them" => ["press esc", "type \"wikipedia.org\" into the address bar", "press enter"],
            "a step between them" => ["type \"wikipedia.org\" into the address bar", "press esc", "press enter"],
            "the first is deleted" => ["press enter", "click the search box"],
            _ => ["type \"wikipedia.org\" into the address bar", "click the search box"],
        };
        if (now.Length < steps.Steps.Count)
        {
            await steps.Steps[change.Contains("first", StringComparison.Ordinal) ? 0 : 1].DeleteCommand.RunAsync();
        }

        foreach (var (row, text) in steps.Steps.Zip(now))
        {
            row.Text = text;
        }

        steps.Note.ShouldBeNull();
        (steps.Understood.Site, steps.Understood.IsNotOpenYet, steps.Understood.SpokenSite).ShouldBe(("wikipedia.org", false, "Where: wikipedia.org"));
        raised.ShouldContain(nameof(StepsViewModel.Note));
        raised.ShouldContain(nameof(UnderstoodViewModel.IsNotOpenYet));
        raised.ShouldContain(nameof(UnderstoodViewModel.SpokenSite));

        await RunAsync(steps);
        var plan = _vera.Session.Plans.ShouldHaveSingleItem();
        plan.Note.ShouldBeNull();
        plan.Steps.Select(s => s.ToString()).ShouldBe(now);
    }

    [Fact]
    public async Task Changed_steps_are_the_testers_own()
    {
        var steps = await StepsAsync();
        steps.Steps[0].Text = "click File";
        await RunAsync(steps);

        var plan = _vera.Session.Plans.ShouldHaveSingleItem();
        plan.ProposedByVera.ShouldBeFalse();
        plan.Steps[0].ToString().ShouldBe("click File");
    }

    [Fact]
    public async Task Steps_that_cant_be_read_are_marked_and_nothing_runs()
    {
        var steps = await StepsAsync();
        await steps.AddCommand.RunAsync();
        steps.Steps[0].Text = "dance wildly";

        await steps.RunCommand.RunAsync();

        _app.Page.ShouldBe(steps);
        steps.Steps[0].Error.ShouldStartWith("VERA doesn't know this step.");
        steps.Steps[1].Error.ShouldBeNull();
        steps.Steps[2].Error.ShouldBe("Write what to do, or delete this step");
        _vera.Session.Plans.ShouldBeEmpty();

        await steps.Steps[2].DeleteCommand.RunAsync();
        steps.Steps[0].Text = "click File";
        steps.Steps[0].Error.ShouldBeNull();
        steps.Steps.Select(s => s.Number).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task A_test_without_steps_cant_run()
    {
        var steps = await StepsAsync();
        await steps.Steps[0].DeleteCommand.RunAsync();
        await steps.Steps[0].DeleteCommand.RunAsync();

        await steps.RunCommand.RunAsync();

        steps.Error.ShouldBe("Add a step first");
    }

    [Fact]
    public async Task Risky_steps_and_a_test_that_checks_nothing_are_pointed_out()
    {
        var steps = await StepsAsync();

        steps.Steps[1].Text = "click Delete";
        steps.Warning!.ShouldContain("step 2");
        steps.Steps[1].Text = "click View";
        steps.Warning!.ShouldStartWith("No step checks a result");
    }

    [Fact]
    public async Task Back_from_the_steps_keeps_what_was_written()
    {
        var steps = await StepsAsync();

        await steps.BackCommand.RunAsync();

        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe("Insert a rectangle");
    }

    [Fact]
    public async Task Run_again_keeps_what_VERA_understood()
    {
        var sheet = new TaskSheet("A rectangle is inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"])], []);
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle")) { Sheet = sheet });
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Sheet = plan.Sheet });
        var steps = await StepsAsync();

        // Also when the tester changed the steps.
        steps.Steps[0].Text = "click File";
        await RunAsync(steps);
        await ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync();
        await Until(() => _vera.Session.Plans.Count == 2 && _app.Page is ResultViewModel);
        await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();
        await RunAsync(_app.Page.ShouldBeOfType<StepsViewModel>());

        // From the file: the past tests, and a past test's result.
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();
        await RunAsync(_app.Page.ShouldBeOfType<StepsViewModel>());
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].OpenCommand.RunAsync();
        await ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync();
        await RunAsync(_app.Page.ShouldBeOfType<StepsViewModel>());

        _vera.Session.Plans.Count.ShouldBe(5);
        _vera.Session.Plans.ShouldAllBe(p => p.Sheet != null && p.Sheet.Goal == sheet.Goal);
        _vera.Past.List()[0].Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBe(["expect the rectangle"]);
    }

    [Fact]
    public async Task The_steps_page_shows_what_VERA_understood()
    {
        var steps = await StepsAsync(Sheet with { StartsFrom = "A document is open", Assumed = ["Any rectangle counts"] });

        var understood = steps.Understood.ShouldNotBeNull();
        understood.Goal.ShouldBe("A rectangle is inserted");
        understood.StartsFrom.ShouldBe("A document is open");
        understood.Conditions.Select(c => (c.Text, c.State, c.StateText)).ShouldBe([("A rectangle is shown", null, "")]);
        understood.HasAssumed.ShouldBeTrue();
        understood.Assumed.ShouldBe(["Any rectangle counts"]);
        steps.Warning.ShouldBeNull();
    }

    [Fact]
    public async Task Without_a_sheet_the_steps_page_is_as_before()
    {
        var steps = await StepsAsync();

        steps.Understood.ShouldBeNull();
        steps.Warning.ShouldBeNull();
        await RunAsync(steps);
        _app.Page.ShouldBeOfType<ResultViewModel>().Understood.ShouldBeNull();
        _vera.Session.Plans.ShouldHaveSingleItem().Sheet.ShouldBeNull();
    }

    [Fact]
    public async Task A_condition_nothing_checks_is_a_warning()
    {
        var steps = await StepsAsync(Sheet with { PassesWhen = [.. Sheet.PassesWhen, new PassCondition("It is red.", []), new PassCondition("It is big", [])] });

        steps.Warning.ShouldBe("Nothing checks: It is red; It is big. The test can't pass until a step checks it, or you leave it out.");
        steps.Understood!.Conditions.Select(c => c.CanLeaveOut).ShouldBe([false, true, true]);

        // It comes after what the page warned about already, and doesn't hide it.
        steps.Steps[0].Text = "click Delete";
        steps.Warning!.Split('\n').ShouldBe([
            "Look at step 1: it may send, change or delete something.",
            "Nothing checks: It is red; It is big. The test can't pass until a step checks it, or you leave it out.",
        ]);
    }

    [Fact]
    public async Task A_condition_whose_step_is_changed_or_deleted_is_a_warning()
    {
        const string Warning = "Nothing checks: A rectangle is shown. The test can't pass until a step checks it, or you leave it out.";
        var steps = await StepsAsync(Sheet);
        var condition = steps.Understood!.Conditions.ShouldHaveSingleItem();
        condition.CanLeaveOut.ShouldBeFalse();

        steps.Steps[1].Text = "expect the circle";
        steps.Warning.ShouldBe(Warning);
        condition.CanLeaveOut.ShouldBeTrue();

        // As VERA reads it, not letter by letter.
        steps.Steps[1].Text = "  Expect the rectangle ";
        steps.Warning.ShouldBeNull();
        condition.CanLeaveOut.ShouldBeFalse();

        await steps.Steps[1].DeleteCommand.RunAsync();
        steps.Warning!.ShouldStartWith("No step checks a result");
        steps.Warning.ShouldEndWith($"\n{Warning}");
        condition.CanLeaveOut.ShouldBeTrue();

        await steps.AddCommand.RunAsync();
        steps.Steps[1].Text = "expect the rectangle";
        steps.Warning.ShouldBeNull();
        condition.CanLeaveOut.ShouldBeFalse();
    }

    [Fact]
    public async Task A_condition_can_be_left_out()
    {
        var steps = await StepsAsync(Sheet with { PassesWhen = [.. Sheet.PassesWhen, new PassCondition("It is red", []), new PassCondition("It is big", [])] });

        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        steps.Warning.ShouldBe("Nothing checks: It is big. The test can't pass until a step checks it, or you leave it out.");
        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();

        steps.Warning.ShouldBeNull();
        steps.Understood!.Conditions.Select(c => c.Text).ShouldBe(["A rectangle is shown"]);
        await RunAsync(steps);
        var plan = _vera.Session.Plans.ShouldHaveSingleItem();
        plan.Sheet.ShouldNotBeNull().PassesWhen.ShouldBe(Sheet.PassesWhen);
        plan.ProposedByVera.ShouldBeTrue();
    }

    // The session that wrote the first steps writes the rest.
    [Fact]
    public async Task An_unfinished_test_goes_on_when_it_runs_again()
    {
        var steps = await UnfinishedAsync();

        await RunAsync(steps);
        await ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync();
        await Until(() => _vera.Session.Plans.Count == 2 && _app.Page is ResultViewModel);
        await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();
        _app.Page.ShouldBeOfType<StepsViewModel>().LooksAgain.ShouldBeTrue();

        _vera.Session.Plans.ShouldAllBe(p => p.LookAgain);
    }

    // Later nobody knows how it went on: the few steps it has would pass without testing anything.
    [Theory]
    [InlineData("the list")]
    [InlineData("its result")]
    [InlineData("its result, to change the steps")]
    public async Task A_saved_unfinished_test_is_written_again(string from)
    {
        await RunAsync(await UnfinishedAsync());
        await _app.PastCommand.RunAsync();
        var row = ((PastTestsViewModel)_app.Page!).Past[0];
        if (from == "the list")
        {
            await row.AgainCommand.RunAsync();
        }
        else
        {
            await row.OpenCommand.RunAsync();
            var result = (ResultViewModel)_app.Page!;
            await (from == "its result" ? result.RunAgainCommand : result.ChangeStepsCommand).RunAsync();
        }

        await WrittenAgainAsync();
        _app.Talk.Lines[0].Text.ShouldBe("Insert a rectangle");
    }

    // Another session never saw the task.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_unfinished_test_is_written_again_when_its_session_is_gone(bool closed)
    {
        await RunAsync(await UnfinishedAsync());
        var result = (ResultViewModel)_app.Page!;
        if (closed)
        {
            _vera.Running[0] = FakeVera.Word with { ProcessId = 99 };
        }
        else
        {
            await _app.SettingsCommand.RunAsync();
            ((SettingsViewModel)_app.Page!).Look.ComputerVision = true;
            _vera.NewSessions = true;
            await _app.TestCommand.RunAsync();
            _app.Page.ShouldBe(result);
        }

        await result.RunAgainCommand.RunAsync();

        await WrittenAgainAsync();
    }

    private async Task WrittenAgainAsync()
    {
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text.ShouldBe("Insert a rectangle");
        write.Answer.ShouldBe("This test stopped before all its steps were written, so VERA has to write them again.");
        write.ShowsAnswer.ShouldBeTrue();
        _vera.Session.Plans.Count.ShouldBe(1);

        await write.MakeStepsCommand.RunAsync();
        _app.Page.ShouldBeOfType<StepsViewModel>().Name.ShouldBe("Insert a rectangle");
    }

    // The first steps end with "look again", and the test stops in them.
    private Task<StepsViewModel> UnfinishedAsync()
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(new TestResult(
            Verdict.Inconclusive, false, [.. plan.Steps.Select(s => new TestStep(s, null))], "VERA couldn't get there.") { Unfinished = plan.LookAgain });
        return StepsAsync(Sheet, more: true);
    }

    // Run again and Change the steps take the sheet from the result or from the file, not from the model.
    [Fact]
    public async Task A_condition_left_out_stays_out()
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Sheet = plan.Sheet });
        var steps = await StepsAsync(Sheet with { PassesWhen = [.. Sheet.PassesWhen, new PassCondition("It is red", [])] });

        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        await RunAsync(steps);
        await ((ResultViewModel)_app.Page!).RunAgainCommand.RunAsync();
        await Until(() => _vera.Session.Plans.Count == 2 && _app.Page is ResultViewModel);
        await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();
        await RunAsync(_app.Page.ShouldBeOfType<StepsViewModel>());
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();
        await RunAsync(_app.Page.ShouldBeOfType<StepsViewModel>());
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].OpenCommand.RunAsync();
        await ((ResultViewModel)_app.Page!).ChangeStepsCommand.RunAsync();
        var last = _app.Page.ShouldBeOfType<StepsViewModel>();
        last.Understood!.Conditions.Select(c => c.Text).ShouldBe(["A rectangle is shown"]);
        await RunAsync(last);

        _vera.Session.Plans.Count.ShouldBe(5);
        _vera.Session.Plans.ShouldAllBe(p => p.Sheet!.PassesWhen.Count == 1 && p.Sheet.PassesWhen[0].Text == "A rectangle is shown");
    }

    [Theory]
    [InlineData(false, "Run the test. Left out: It is red; It is big.")]
    [InlineData(true, "I changed the steps. Left out: It is red; It is big. Run these:\n1. click File\n2. expect the rectangle")]
    public async Task What_was_left_out_is_said_and_saved(bool changed, string line)
    {
        var steps = await StepsAsync(Sheet with { PassesWhen = [.. Sheet.PassesWhen, new PassCondition("It is red.", []), new PassCondition("It is big", [])] });
        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        await steps.Understood!.Conditions[1].LeaveOutCommand.RunAsync();
        if (changed)
        {
            steps.Steps[0].Text = "click File";
        }

        await RunAsync(steps);

        _vera.Past.List()[0].Talk.ShouldNotBeNull().Where(l => !l.ByVera).Last().Text.ShouldBe(line);
    }

    // More steps come later, and they may check it.
    [Fact]
    public async Task When_VERA_looks_again_an_unchecked_condition_is_no_warning()
    {
        var steps = await StepsAsync(Sheet with { PassesWhen = [new PassCondition("It is red", [])] }, more: true);

        steps.LooksAgain.ShouldBeTrue();
        steps.Warning.ShouldBeNull();
        steps.Understood!.Conditions.ShouldHaveSingleItem().CanLeaveOut.ShouldBeFalse();
    }

    [Fact]
    public void The_result_shows_each_condition()
    {
        var sheet = Sheet with
        {
            PassesWhen =
            [
                new PassCondition("Shown", ["expect a"]), new PassCondition("Red", ["expect b"]), new PassCondition("Big", []),
                new PassCondition("Saved", ["expect c"]), new PassCondition("Closed", ["expect d"]),
            ],
        };
        var test = new PastTest(
            "Insert a rectangle", "Word", DateTimeOffset.Now, "Failed",
            [new("expect a", "Done", null, null), new("expect b", "CheckFailed", null, null), new("expect c", null, null, null), new("expect d", "FromALaterVersion", null, null)],
            true, Sheet: sheet);

        var understood = new ResultViewModel(_app, test, session: null).Understood.ShouldNotBeNull();

        understood.Goal.ShouldBe("A rectangle is inserted");
        understood.Conditions.Select(c => (c.Text, c.State, c.StateText)).ShouldBe([
            ("Shown", ConditionState.Met, "Met"), ("Red", ConditionState.NotMet, "Not met"), ("Big", ConditionState.NotChecked, "Not checked"),
            ("Saved", ConditionState.NotChecked, "Not checked"), ("Closed", ConditionState.NotChecked, "Not checked"),
        ]);
        understood.Conditions.ShouldAllBe(c => !c.CanLeaveOut);
    }

    private static readonly TaskSheet Sheet = new("A rectangle is inserted", null, [new PassCondition("A rectangle is shown", ["expect the rectangle"])], []);

    private async Task<WriteTestViewModel> WriteAsync(string text = "")
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text = text;
        return write;
    }

    private async Task<StepsViewModel> StepsAsync()
    {
        await (await WriteAsync("Insert a rectangle")).MakeStepsCommand.RunAsync();
        return _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    private Task<StepsViewModel> StepsAsync(TaskSheet sheet, bool more = false)
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("", FakeSession.Steps("click Insert", "expect the rectangle"), More: more) { Sheet = sheet });
        return StepsAsync();
    }

    private const string WhyFirst = "Chrome shows google.com, so VERA opens wikipedia.org first.";

    // Another site is open than the one the test is about.
    private Task<StepsViewModel> SiteFirstAsync()
    {
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Sheet = plan.Sheet });
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal(
            "I'll look for cats.", FakeSession.Steps("type \"wikipedia.org\" into the address bar", "press enter"), More: true)
        {
            Sheet = new TaskSheet("Cats are found", null, [], []) { Site = "wikipedia.org" },
            Note = WhyFirst,
        });
        return StepsAsync();
    }

    private async Task RunAsync(StepsViewModel steps)
    {
        await steps.RunCommand.RunAsync();
        await Until(() => _app.Page is ResultViewModel);
    }

    private async Task AnswerAsync(bool yes)
    {
        await Until(() => _app.HasQuestion);
        _app.Question!.Close(yes ? Reply.Yes : Reply.No);
        await Until(() => !_app.HasQuestion);
    }

    /// <summary>Does what starts a run, or ends the one that is on, and waits for the whole of it.</summary>
    /// <remarks>VERA still works on its files when the result shows, and reads the past tests for it, so a test must not end or look at them before.</remarks>
    internal static async Task RunToEndAsync(AppViewModel app, Func<Task> start)
    {
        var running = app.Page as RunViewModel;
        void Follow(object? sender, PropertyChangedEventArgs e) => running = app.Page as RunViewModel ?? running;
        app.PropertyChanged += Follow;
        try
        {
            await start();
            await running.ShouldNotBeNull().Ended.WaitAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            app.PropertyChanged -= Follow;
        }

        await app.Page.ShouldBeOfType<ResultViewModel>().Comparing.WaitAsync(TestContext.Current.CancellationToken);
    }

    internal static Task RunToEndAsync(AppViewModel app, Action start) => RunToEndAsync(app, () =>
    {
        start();
        return Task.CompletedTask;
    });

    internal static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        done().ShouldBeTrue();
    }
}
