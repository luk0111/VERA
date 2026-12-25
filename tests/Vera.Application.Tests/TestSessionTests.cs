using System.Text.Json;

using Microsoft.Extensions.AI;

using Vera.Core;
using Vera.Files;
using Vera.Knowledge;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>One test of one app from the question to the result, with a made-up app and no screen.</summary>
public sealed class TestSessionTests : IDisposable
{
    private const string TwoSteps = "I'll check it.\n<steps>\npress enter\nexpect title contains \"cats\"\n</steps>";
    private const string LooksAgain = "First this.\n<steps>\npress tab\nlook again\n</steps>";
    private const string WrongTitle = "Sure.\n<steps>\nexpect title contains \"dogs\"\n</steps>";

    private const string OnlyAQuestion = "<task>{ \"goal\": \"g\", \"question\": \"Search for what?\" }</task>";
    private const string Write = "Write the steps to test this in the app, with a check at the end: ";
    private const string Answer = "The tester's answer to your question: ";
    private const string Ask = "When the tester doesn't say where to type and several places are possible, ask.";

    private static readonly ConfiguredModel Model = new("local", "Ollama", "Local", "m", false, "");

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-session-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly IRunningAppSource _apps = Substitute.For<IRunningAppSource>();
    private readonly Screen _screen = new();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();

    public TestSessionTests()
    {
        _apps.List().Returns([]);
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window], Png(), []));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_model_sees_the_app_and_what_to_test()
    {
        TestSession? session = null;
        var wasWriting = false;
        var client = new FakeChatClient(TwoSteps) { AfterChunk = _ => wasWriting = session!.IsWriting };

        session = Session(client);
        session.IsWriting.ShouldBeFalse();
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);
        wasWriting.ShouldBeTrue();
        session.IsWriting.ShouldBeFalse();

        proposal.Steps.Count.ShouldBe(2);
        client.Calls[0][0].Text.ShouldContain("Shop - cats");
        client.Calls[0][^1].Text.ShouldContain("Search for cats");
    }

    [Fact]
    public async Task An_app_that_cant_be_read_says_why()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is closed."));

        var error = await Should.ThrowAsync<InvalidOperationException>(() => Session(new FakeChatClient(TwoSteps)).WriteStepsAsync("Search", Ct));

        error.Message.ShouldBe("The app is closed.");
    }

    [Fact]
    public async Task A_test_that_works_passes_and_tells_every_step()
    {
        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter", "expect title contains \"cats\""), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Problem.ShouldBeNull();
        result.Steps.Select(s => s.Result!.Outcome).ShouldBe([StepOutcome.Done, StepOutcome.Done]);
        _screen.Finished.Select(s => s.Number).ShouldBe([1, 2]);
        _screen.Activities.ShouldContain(a => a.Number == 2);
    }

    [Fact]
    public async Task A_test_reports_the_parts_of_its_steps()
    {
        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter", "expect title contains \"cats\""), _screen, true, Ct);

        _screen.Activities.ShouldAllBe(a => a.Parts != null);
        _screen.Finished[0].Parts.ShouldBe([
            new(StepPartKind.Page, PartState.Done, "Shop - cats"),
            new(StepPartKind.Do, PartState.Done, "pressed enter"),
            new(StepPartKind.Check, PartState.NotSure, "Nothing changed on the screen")]);
        result.Steps[1].Result!.Parts!.Select(p => p.Kind).ShouldBe([StepPartKind.Page, StepPartKind.Check]);
    }

    [Fact]
    public async Task A_check_that_doesnt_hold_is_a_found_problem_and_the_rest_isnt_run()
    {
        var result = await Session(new FakeChatClient()).RunAsync(Plan("expect title contains \"dogs\"", "press enter"), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Problem.ShouldBe(result.Steps[0].Result!.Message);
        result.Steps[1].Result.ShouldBeNull();
    }

    [Fact]
    public async Task Later_steps_are_numbered_after_the_first_ones()
    {
        var client = new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] };
        var session = Session(client);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Select(s => s.Step.ToString()).ShouldBe(["press tab", "press enter", "expect title contains \"cats\""]);
        _screen.Finished.Select(s => s.Number).ShouldBe([1, 2, 3]);
        _screen.More.ShouldBe(["press enter", "expect title contains \"cats\""]);
        _screen.Looked.ShouldBe(1);
    }

    [Fact]
    public async Task A_step_that_changed_nothing_is_named_by_its_number_in_the_whole_test()
    {
        var window = new UiElement(0, "Window", "Shop - dogs", new ScreenRect(0, 0, 400, 300), true, "window");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - dogs", [window], Png(), []));
        var session = Session(new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] });
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Problem.ShouldBe("The title is \"Shop - dogs\", which doesn't contain \"cats\". Step 2 didn't seem to change anything.");
    }

    [Fact]
    public async Task A_no_to_risky_next_steps_stops_the_test()
    {
        // Pressing Enter can send something, so steps written later that do it are shown first.
        var session = Session(new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] });
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);
        _screen.Answer = false;

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, true, Ct);

        result.StoppedByTester.ShouldBeTrue();
        result.Unfinished.ShouldBeTrue();
        _screen.Questions.ShouldHaveSingleItem().ShouldContain("press enter");
    }

    [Fact]
    public async Task A_closed_app_is_not_the_apps_mistake()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is closed."));

        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter"), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("The app is closed.");
        result.Steps.ShouldHaveSingleItem().Result.ShouldBeNull();
    }

    [Fact]
    public async Task A_model_that_fails_partway_is_told_in_plain_words()
    {
        var session = Session(new FakeChatClient(LooksAgain) { FailAfterCalls = 1, LaterFailure = new HttpRequestException("no route") });
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("Could not reach Ollama. Start it and try again.");
        result.Steps.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_stop_is_the_testers_not_an_error()
    {
        using var stop = new CancellationTokenSource();
        _adapter.When(a => a.PressKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())).Do(_ => stop.Cancel());

        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter", "press tab"), _screen, true, stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBeNull();
    }

    [Fact]
    public async Task The_next_question_knows_how_the_test_went()
    {
        var client = new FakeChatClient(WrongTitle);
        var session = Session(client);
        var proposal = await session.WriteStepsAsync("Search for dogs", Ct);
        await session.RunAsync(new TestPlan(proposal.Steps, false, ProposedByVera: true), _screen, true, Ct);

        await session.WriteStepsAsync("Try again", Ct);

        client.Calls[^1].ShouldContain(m => m.Text.Contains("check failed"));
    }

    [Fact]
    public async Task With_knowledge_the_sheet_is_asked_for_and_kept()
    {
        var client = new FakeChatClient(Sheet("Cats are found") + "I'll check it.\n<steps>\nclick the magnifier\n</steps>");
        var asked = new List<TestTask>();
        _llm.DecideNextActionAsync(Arg.Do<TestTask>(asked.Add), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(0), null, "Found it"));
        var session = Session(client, UiKnowledge.Default);
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        var button = new UiElement(1, "Button", "Magnifier", new ScreenRect(10, 10, 40, 20), true, "magnifier");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window, button], Png(), []));

        var proposal = await session.WriteStepsAsync("Search for cats", Ct);
        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        client.Calls[0][^1].Text.ShouldBe($"{Write}Search for cats\n{Ask}\n{TaskSheet.Request}");
        proposal.Sheet.ShouldNotBeNull().Goal.ShouldBe("Cats are found");
        result.Sheet.ShouldBe(proposal.Sheet);
        asked.ShouldNotBeEmpty();
        asked[0].Goal.ShouldBe("Cats are found");
    }

    [Theory]
    [InlineData("Notepad.exe", "a text editor")]
    [InlineData("olk", "an email app")]
    public async Task An_editor_is_told_where_to_write(string program, string kind)
    {
        var client = new FakeChatClient(TwoSteps);

        await Session(client, UiKnowledge.Default, program).WriteStepsAsync("Write hello", Ct);

        client.Calls[0][^1].Text.ShouldBe(
            $"{Write}Write hello\nThis is {kind}. When the tester doesn't say where to type, write: type \"…\" into the main writing area\n{TaskSheet.Request}");
    }

    [Fact]
    public async Task In_a_browser_the_model_may_ask()
    {
        var client = new FakeChatClient(TwoSteps);

        await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Write hello", Ct);

        client.Calls[0][^1].Text.ShouldContain($"\n{Ask} Never ask how to get to a site or where to type its address: it always goes into the address bar.\n");
    }

    [Fact]
    public async Task A_plan_in_words_doesnt_come_back_every_time()
    {
        const string InWords = "To test that:\n1. Click the search box.\n2. Type \"cats\" and press Enter.";
        var client = new FakeChatClient(InWords) { LaterReplies = [[InWords], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default, "chrome");

        var first = await session.WriteStepsAsync("Search for cats", Ct);
        var second = await session.WriteStepsAsync("Search for cats", Ct);

        first.Problem.ShouldNotBeNull();
        client.Calls[2].ShouldNotContain(m => m.Role == ChatRole.Assistant);
        second.Steps.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_model_is_told_to_go_to_the_right_page_first()
    {
        var client = new FakeChatClient(TwoSteps);

        await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Search for cats on Wikipedia", Ct);

        var told = client.Calls[0][^1].Text;
        told.ShouldContain("isn't where the test starts");
        told.ShouldContain("address bar");
        told.ShouldContain("<steps>");
    }

    [Fact]
    public async Task Without_knowledge_no_sheet_is_asked_for()
    {
        var client = new FakeChatClient(OnlyAQuestion);
        var session = Session(client);

        await session.WriteStepsAsync("Search", Ct);
        await session.WriteStepsAsync("Cats", Ct);

        client.Calls[0][^1].Text.ShouldBe($"{Write}Search");
        client.Calls[1][^1].Text.ShouldBe($"{Write}Cats");
    }

    [Fact]
    public async Task An_answer_goes_with_the_question()
    {
        var client = new FakeChatClient(OnlyAQuestion) { LaterReplies = [[TwoSteps], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);

        (await session.WriteStepsAsync("Search", Ct)).Steps.ShouldBeEmpty();
        await session.WriteStepsAsync(" Cats ", Ct);
        await session.WriteStepsAsync("Search for dogs", Ct);

        client.Calls[1][^1].Text.ShouldBe($"{Answer}Cats\n{Write}Search\n{Ask}\n{TaskSheet.Request}");
        client.Calls[2][^1].Text.ShouldStartWith($"{Write}Search for dogs\n");
    }

    // Without the test again, the model forgets the steps' forms: the answer alone says nothing about them.
    [Fact]
    public async Task Every_answer_repeats_the_test_it_is_about()
    {
        var client = new FakeChatClient(OnlyAQuestion) { LaterReplies = [[OnlyAQuestion], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);

        await session.WriteStepsAsync("Search", Ct);
        await session.WriteStepsAsync("Animals", Ct);
        await session.WriteStepsAsync("Cats", Ct);

        client.Calls[2][^1].Text.ShouldStartWith($"{Answer}Cats\n{Write}Search\n");
    }

    [Fact]
    public async Task A_test_that_ran_ends_the_question()
    {
        var client = new FakeChatClient(OnlyAQuestion);
        var session = Session(client, UiKnowledge.Default);
        await session.WriteStepsAsync("Search", Ct);

        await session.RunAsync(Plan("press tab"), _screen, false, Ct);
        await session.WriteStepsAsync("Search for cats", Ct);

        client.Calls[^1][^1].Text.ShouldStartWith(Write);
    }

    [Fact]
    public async Task An_app_that_cant_be_read_or_a_stop_keeps_the_question_open()
    {
        using var stop = new CancellationTokenSource();
        var stopNow = false;
        var client = new FakeChatClient(OnlyAQuestion)
        {
            LaterReplies = [["Sure", "."], [TwoSteps]],
            AfterChunk = _ =>
            {
                if (stopNow)
                {
                    stop.Cancel();
                }
            },
        };
        var session = Session(client, UiKnowledge.Default);
        await session.WriteStepsAsync("Search", Ct);

        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is closed."), _ => Task.CompletedTask);
        await Should.ThrowAsync<InvalidOperationException>(() => session.WriteStepsAsync("Cats", Ct));
        stopNow = true;
        await Should.ThrowAsync<OperationCanceledException>(() => session.WriteStepsAsync("Cats", stop.Token));
        stopNow = false;
        await session.WriteStepsAsync("Cats", Ct);

        client.Calls[^1][^1].Text.ShouldStartWith($"{Answer}Cats\n{Write}Search\n");
    }

    [Fact]
    public async Task An_answer_whose_steps_are_written_again_still_has_its_sheet()
    {
        const string Bad = "Sure.\n<steps>\nrun it\n</steps>";
        var client = new FakeChatClient(OnlyAQuestion) { LaterReplies = [[Bad], [Sheet("Cats are found") + TwoSteps], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        await session.WriteStepsAsync("Search", Ct);

        var proposal = await session.WriteStepsAsync("Cats", Ct);
        await session.WriteStepsAsync("Search for dogs", Ct);

        client.Calls[1][^1].Text.ShouldStartWith($"{Answer}Cats\n{Write}Search\n");
        proposal.Sheet.ShouldNotBeNull().Goal.ShouldBe("Cats are found");
        client.Calls[^1][^1].Text.ShouldStartWith($"{Write}Search for dogs\n");
    }

    [Fact]
    public async Task An_answer_whose_reply_cant_be_used_is_sent_as_an_answer_again()
    {
        const string Bad = "Sure.\n<steps>\nrun it\n</steps>";
        var client = new FakeChatClient(OnlyAQuestion) { LaterReplies = [[Bad], [Bad], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        await session.WriteStepsAsync("Search", Ct);

        (await session.WriteStepsAsync("Cats", Ct)).Problem.ShouldNotBeNull();
        await session.WriteStepsAsync("Cats", Ct);

        client.Calls[^1][^1].Text.ShouldStartWith($"{Answer}Cats\n{Write}Search\n");
    }

    [Fact]
    public async Task A_later_part_is_told_what_is_still_unchecked()
    {
        var first = Sheet("Cats are found", ("The tab moved", "2"), ("The title says cats", ""), ("The list is full", ""))
            + "First this.\n<steps>\npress tab\nexpect title contains \"Shop\"\nlook again\n</steps>";
        var next = Sheet("Other", ("the title says cats", "2")) + TwoSteps;
        var client = new FakeChatClient(first) { LaterReplies = [[next]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        client.Calls[^1][^1].Text.ShouldBe(
            $"{ChatSession.NextBatchRequest}\nStill to check: [\"The title says cats\",\"The list is full\"]. Write the <task> block again with these passesWhen texts and the numbers of the steps that check them.");
        var sheet = result.Sheet.ShouldNotBeNull();
        sheet.Goal.ShouldBe("Cats are found");
        sheet.PassesWhen.Select(c => c.Text).ShouldBe(["The tab moved", "The title says cats", "The list is full"]);
        sheet.PassesWhen[1].Checks.ShouldBe(["expect title contains \"cats\""]);
    }

    [Theory]
    [InlineData("The article opens", "The article opens.")]
    [InlineData("The article opens", "the article  opens")]
    public async Task A_condition_a_later_part_writes_a_little_differently_is_checked(string text, string again)
    {
        var first = Sheet("g", (text, "")) + "First.\n<steps>\npress tab\nlook again\n</steps>";
        var client = new FakeChatClient(first) { LaterReplies = [[Sheet("g", (again, "2")) + TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Text.ShouldBe(text);
    }

    // Written one after another, nobody could tell where such a condition ends.
    [Fact]
    public async Task What_is_still_unchecked_is_sent_as_a_list_of_texts()
    {
        const string Condition = "The list shows cats; it's în ordine";
        var first = Sheet("g", (Condition, ""), ("It says \\\"done\\\"", "")) + "First.\n<steps>\npress tab\nlook again\n</steps>";
        var client = new FakeChatClient(first) { LaterReplies = [[Sheet("g", (Condition, "2")) + TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        var note = client.Calls[^1][^1].Text.Split("\nStill to check: ")[1].Split(". Write the <task> block again")[0];
        JsonSerializer.Deserialize<string[]>(note).ShouldBe([Condition, "It says \"done\""]);
        note.ShouldContain("în ordine");
        result.Problem.ShouldBe("VERA didn't check: It says \"done\".");
    }

    [Fact]
    public async Task With_everything_checked_the_next_part_is_asked_as_before()
    {
        var first = Sheet("g", ("The window is the shop's", "1")) + "First.\n<steps>\nexpect title contains \"Shop\"\nlook again\n</steps>";
        var client = new FakeChatClient(first) { LaterReplies = [[TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        await session.RunAsync(Plan(proposal), _screen, false, Ct);

        client.Calls[^1][^1].Text.ShouldBe(ChatSession.NextBatchRequest);
    }

    // The step is in the first part of the test, or the last one of the parts before.
    [Theory]
    [InlineData(1, WrongTitle)]
    [InlineData(2, LooksAgain, WrongTitle)]
    [InlineData(1, "Next.\n<steps>\nexpect title contains \"cats\"\nlook again\n</steps>", WrongTitle)]
    [InlineData(2, "Next.\n<steps>\npress tab\nexpect title contains \"dogs\"\n</steps>")]
    public async Task A_later_part_that_fails_names_the_step_that_changed_nothing(int step, params string[] later)
    {
        var session = Session(new FakeChatClient(LooksAgain) { LaterReplies = [.. later.Select(reply => new[] { reply })] });

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct);

        result.Problem.ShouldBe($"The title is \"Shop - cats\", which doesn't contain \"dogs\". Step {step} didn't seem to change anything.");
    }

    // Another run of the same test starts anew.
    [Fact]
    public async Task What_changed_nothing_is_forgotten_after_the_test()
    {
        var session = Session(new FakeChatClient());
        await session.RunAsync(Plan("press tab"), _screen, false, Ct);

        var result = await session.RunAsync(Plan("expect title contains \"dogs\""), _screen, false, Ct);

        result.Problem.ShouldBe("The title is \"Shop - cats\", which doesn't contain \"dogs\".");
    }

    [Fact]
    public async Task A_sheet_that_only_a_later_part_has_is_used()
    {
        var client = new FakeChatClient(LooksAgain) { LaterReplies = [[Sheet("Cats are found") + TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        client.Calls[^1][^1].Text.ShouldBe(ChatSession.NextBatchRequest);
        result.Sheet.ShouldNotBeNull().Goal.ShouldBe("Cats are found");
    }

    [Fact]
    public async Task Without_a_sheet_the_test_runs_as_before()
    {
        var client = new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Sheet.ShouldBeNull();
        client.Calls[^1][^1].Text.ShouldBe(ChatSession.NextBatchRequest);
    }

    // Told to write "one short sentence, then the steps", a model leaves the sheet out.
    private const string SheetAgain = " Write the <task> block again too, before the sentence, with the numbers of the new steps.";
    private const string Unusable = "Sure.\n<steps>\nrun it\n</steps>";

    [Fact]
    public async Task Steps_written_again_for_the_first_message_are_asked_for_with_the_sheet()
    {
        var client = new FakeChatClient(Unusable) { LaterReplies = [[TwoSteps]] };

        await Session(client, UiKnowledge.Default).WriteStepsAsync("Search", Ct);

        client.Calls[1][^1].Text.ShouldBe(RefusedNote() + SheetAgain);
    }

    [Fact]
    public async Task Without_knowledge_steps_written_again_are_asked_for_as_before()
    {
        var client = new FakeChatClient(Unusable) { LaterReplies = [[TwoSteps]] };

        // The tester's own words may name the tag; no sheet was asked for.
        await Session(client).WriteStepsAsync("Type <task> into the search field", Ct);

        client.Calls[1][^1].Text.ShouldBe(RefusedNote());
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("1", false)]
    public async Task Steps_written_again_for_a_later_part_ask_for_the_sheet_only_when_the_part_did(string checkedBy, bool asked)
    {
        var first = Sheet("g", ("<task> is shown", checkedBy)) + "First.\n<steps>\nexpect title contains \"Shop\"\nlook again\n</steps>";
        var client = new FakeChatClient(first) { LaterReplies = [[Unusable], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        await session.RunAsync(Plan(proposal), _screen, false, Ct);

        client.Calls[^1][^1].Text.ShouldBe(RefusedNote() + (asked ? SheetAgain : ""));
    }

    [Fact]
    public async Task The_goal_reaches_the_model_in_a_later_part_too()
    {
        var client = new FakeChatClient(Sheet("Cats are found") + LooksAgain) { LaterReplies = [["Now.\n<steps>\nclick the magnifier\n</steps>"]] };
        var asked = new List<TestTask>();
        _llm.DecideNextActionAsync(Arg.Do<TestTask>(asked.Add), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "Found it"));
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        var button = new UiElement(1, "Button", "Magnifier", new ScreenRect(10, 10, 40, 20), true, "magnifier");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window, button], Png(), []));
        var session = Session(client, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        await session.RunAsync(Plan(proposal), _screen, false, Ct);

        asked.ShouldHaveSingleItem().Goal.ShouldBe("Cats are found");
    }

    [Fact]
    public async Task An_empty_reply_keeps_the_question_open()
    {
        var client = new FakeChatClient(OnlyAQuestion) { LaterReplies = [[""], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default);
        await session.WriteStepsAsync("Search", Ct);

        (await session.WriteStepsAsync("Cats", Ct)).Steps.ShouldBeEmpty();
        await session.WriteStepsAsync("Cats", Ct);

        client.Calls[^1][^1].Text.ShouldStartWith($"{Answer}Cats\n{Write}Search\n");
    }

    [Fact]
    public async Task A_browser_that_shows_a_known_chat_is_told_where_to_write()
    {
        var client = new FakeChatClient(TwoSteps);
        var window = new UiElement(0, "Window", "WhatsApp - Google Chrome", new ScreenRect(0, 0, 400, 300), true, "window");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("WhatsApp - Google Chrome", [window], Png(), []));

        await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Write hello", Ct);

        client.Calls[0][^1].Text.ShouldContain("\nThis is a chat app. When the tester doesn't say where to type, write: type \"…\" into the main writing area\n");
    }

    [Fact]
    public async Task A_condition_nothing_checked_keeps_the_test_from_passing()
    {
        var sheet = Sheeted(("The title says cats", "expect title contains \"cats\""), ("The list is full.", null), ("The tab moved", null));

        var result = await Session(new FakeChatClient()).RunAsync(
            Plan("press enter", "expect title contains \"cats\"") with { Sheet = sheet }, _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.StoppedByTester.ShouldBeFalse();
        result.Problem.ShouldBe("VERA didn't check: The list is full; The tab moved.");
        result.Steps.ShouldAllBe(s => s.Result!.Outcome == StepOutcome.Done);
    }

    [Fact]
    public async Task A_test_that_checked_everything_passes()
    {
        var sheet = Sheeted(("The title says cats", "expect title contains \"cats\""));

        var result = await Session(new FakeChatClient()).RunAsync(Plan("expect title contains \"cats\"") with { Sheet = sheet }, _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Problem.ShouldBeNull();
    }

    [Fact]
    public async Task A_failed_check_stays_a_failed_test()
    {
        var sheet = Sheeted(("The list is full", null));

        var result = await Session(new FakeChatClient()).RunAsync(Plan("expect title contains \"dogs\"") with { Sheet = sheet }, _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Problem.ShouldBe(result.Steps[0].Result!.Message);
    }

    [Fact]
    public async Task A_stopped_test_stays_stopped()
    {
        using var stop = new CancellationTokenSource();
        _adapter.When(a => a.PressKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())).Do(_ => stop.Cancel());

        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter") with { Sheet = Sheeted(("x", null)) }, _screen, false, stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Problem.ShouldBeNull();
    }

    [Fact]
    public async Task A_check_from_an_earlier_part_counts()
    {
        var first = Sheet("g", ("The window is the shop's", "1")) + "First.\n<steps>\nexpect title contains \"Shop\"\nlook again\n</steps>";
        var session = Session(new FakeChatClient(first) { LaterReplies = [[TwoSteps]] }, UiKnowledge.Default);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(Plan(proposal), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
    }

    [Fact]
    public async Task A_typed_secret_is_hidden_in_the_sheet()
    {
        const string Secret = "s3cret-pin";
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        var box = new UiElement(1, "Edit", "Pin", new ScreenRect(10, 10, 80, 20), true, "pin", "");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window, box], Png(), []));
        _secrets.GetAsync("pin", Arg.Any<CancellationToken>()).Returns(Secret);
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "Found it"));
        var sheet = new TaskSheet(
            $"Sign in with {Secret}", $"{Secret} is set", [new PassCondition($"{Secret} is accepted", [])], [$"The pin is {Secret}"], $"Is it {Secret}?");

        var result = await Session(new FakeChatClient()).RunAsync(Plan("type \"{{secret:pin}}\" into Pin") with { Sheet = sheet }, _screen, false, Ct);

        result.Steps.ShouldHaveSingleItem().Result!.Outcome.ShouldBe(StepOutcome.Done);

        var hidden = result.Sheet.ShouldNotBeNull();
        string[] texts = [hidden.Goal, hidden.StartsFrom!, hidden.PassesWhen[0].Text, hidden.Assumed[0], hidden.Question!, result.Problem!];
        texts.ShouldAllBe(t => !t.Contains(Secret) && t.Contains(SecretPlaceholder.MaskText));
    }

    // A check is a step's own text: masked, it would no longer be found among the steps, and the test could never pass.
    [Fact]
    public async Task A_condition_keeps_its_check_when_the_check_names_the_secret()
    {
        const string Secret = "s3cret-pin";
        const string Check = $"expect no \"{Secret}\"";
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        var box = new UiElement(1, "Edit", "Pin", new ScreenRect(10, 10, 80, 20), true, "pin", "");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window, box], Png(), []));
        _secrets.GetAsync("pin", Arg.Any<CancellationToken>()).Returns(Secret);
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "Found it"));
        var plan = Plan("type \"{{secret:pin}}\" into Pin", Check);
        var session = Session(new FakeChatClient());

        var first = await session.RunAsync(plan with { Sheet = Sheeted(($"{Secret} is hidden", Check)) }, _screen, false, Ct);
        var again = await session.RunAsync(plan with { Sheet = first.Sheet }, _screen, false, Ct);

        foreach (var result in new[] { first, again })
        {
            result.Verdict.ShouldBe(Verdict.Passed);
            result.Sheet.ShouldNotBeNull().After(result.Steps.Select(s => (s.Step.ToString()!, s.Result?.Outcome)))
                .ShouldBe([($"{SecretPlaceholder.MaskText} is hidden", ConditionState.Met)]);
        }
    }

    // The model wrote steps for Wikipedia, as if it was open.
    private const string AboutWikipedia =
        """<task>{ "goal": "Cats are found", "startsFrom": "Wikipedia is open", "site": "wikipedia.org", "passesWhen": [{ "text": "The cats are shown.", "checkedBy": [2] }], "assumed": ["In English"] }</task>"""
        + "\nI'll search.\n<steps>\nclick the search box\nexpect title contains \"cats\"\n</steps>";

    private static string About(string site) => AboutWikipedia.Replace("wikipedia.org", site, StringComparison.Ordinal);

    private static readonly string[] ToWikipedia = ["type \"wikipedia.org\" into the address bar", "press enter"];

    [Fact]
    public async Task Another_site_is_left_before_the_test()
    {
        Opens("https://www.google.com/search?q=ana");

        var proposal = await Session(new FakeChatClient(AboutWikipedia), UiKnowledge.Default, "chrome.exe").WriteStepsAsync("Search for cats", Ct);

        proposal.Steps.Select(s => s.ToString()).ShouldBe(ToWikipedia);
        proposal.More.ShouldBeTrue();
        proposal.Problem.ShouldBeNull();
        proposal.Note.ShouldBe("Chrome shows google.com, so VERA opens wikipedia.org first.");
        var sheet = proposal.Sheet.ShouldNotBeNull();
        (sheet.Goal, sheet.StartsFrom, sheet.Site).ShouldBe(("Cats are found", "Wikipedia is open", "wikipedia.org"));
        sheet.Assumed.ShouldBe(["In English"]);
        var condition = sheet.PassesWhen.ShouldHaveSingleItem();
        condition.Text.ShouldBe("The cats are shown.");
        condition.Checks.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("https://wikipedia.org/")]
    [InlineData("https://ro.wikipedia.org/wiki/Pisica?action=edit")]
    public async Task The_right_site_stays_open(string address)
    {
        Opens(address);

        await StaysAsync(AboutWikipedia);
    }

    // No address at all, or one that is no site: there may be something on the page to lose.
    [Theory]
    [InlineData(null)]
    [InlineData("file:///C:/form.html")]
    [InlineData("file://server/form.html")]
    [InlineData("data:text/html,<p>a</p>")]
    [InlineData("chrome-extension://abcdef/form.html")]
    [InlineData("safari-web-extension://abcdef/form.html")]
    [InlineData("devtools://devtools/bundled/devtools_app.html")]
    [InlineData("about:reader?url=https%3A%2F%2Fexample.com%2Fa")]
    public async Task A_site_that_cant_be_read_stays_open(string? address)
    {
        Opens(address);

        await StaysAsync(AboutWikipedia);
    }

    // A half-written mail would be lost.
    [Theory]
    [InlineData("gmail.com", "https://mail.google.com/mail/u/0/", "Inbox (3) - ana@gmail.com - Gmail - Google Chrome")]
    [InlineData("outlook.com", "https://outlook.live.com/mail/0/", "Mail - Ana - Outlook - Google Chrome")]
    public async Task A_site_open_at_another_address_stays_open(string site, string address, string title)
    {
        Opens(address, title);

        await StaysAsync(About(site));
    }

    // The tester may want to click through it.
    [Fact]
    public async Task A_warning_about_the_site_stays_open()
    {
        Opens("chrome-error://chromewebdata/", "Privacy error - Google Chrome");

        await StaysAsync(AboutWikipedia);
    }

    // One line that was read wrong, a file's name in a tab, or a bookmark says too little to leave a page.
    [Theory]
    [InlineData("en.wikipedla.org")]
    [InlineData("invoice.pdf")]
    [InlineData("emag.ro")]
    public async Task A_page_read_off_a_picture_stays_open(string line)
    {
        foreach (var role in new[] { TextLines.Role, VisionRoles.ReadText })
        {
            OpensWithoutPage("Page - Google Chrome", new UiElement(1, role, line, new ScreenRect(50, 10, 200, 20), true, line, line, ElementSource.Vision));

            await StaysAsync(AboutWikipedia);
        }
    }

    // On a Mac the page doesn't say its address, but the address bar is a field.
    [Theory]
    [InlineData("Google - Google Chrome")]
    [InlineData("wikipedia - Google Search - Google Chrome")]
    public async Task On_a_Mac_the_address_bar_counts(string title)
    {
        OpensWithoutPage(title, MacBar("google.com"));

        var proposal = await Session(new FakeChatClient(AboutWikipedia), UiKnowledge.Default, "Google Chrome").WriteStepsAsync("Search for cats", Ct);

        proposal.Steps.Select(s => s.ToString()).ShouldBe(ToWikipedia);
        proposal.Note.ShouldBe("Google Chrome shows google.com, so VERA opens wikipedia.org first.");
    }

    [Theory]
    [InlineData("gmail.com", "mail.google.com", "Inbox (3) - ana@gmail.com - Gmail - Google Chrome")]
    [InlineData("wikipedia.org", "emag.ro", "Cat - Wikipedia - Google Chrome - Ana")]
    public async Task On_a_Mac_a_title_that_names_the_site_keeps_it_open(string site, string bar, string title)
    {
        OpensWithoutPage(title, MacBar(bar));

        await StaysAsync(About(site), "Google Chrome");
    }

    // There is nothing to lose on a page of the browser's own.
    [Theory]
    [InlineData("about:newtab", "New Tab - Google Chrome", "an empty page")]
    [InlineData("about:home", "Home - Google Chrome", "an empty page")]
    [InlineData("about:preferences", "Settings - Google Chrome", "Settings")]
    [InlineData("about:blank", "about:blank - Google Chrome", "an empty page")]
    [InlineData("chrome://newtab/", "New Tab - Google Chrome", "an empty page")]
    [InlineData("chrome://new-tab-page/", "Fil\u0103 nou\u0103 - Google Chrome", "an empty page")]
    [InlineData("edge://newtab/", "New tab - Personal - Microsoft\u200b Edge", "an empty page")]
    [InlineData("chrome://settings/", "Settings - Google Chrome", "Settings")]
    [InlineData("edge://history/all", "History - Microsoft\u200b Edge", "History")]
    [InlineData("chrome://version/", "Google Chrome", "a page of its own")]
    [InlineData("chrome-error://chromewebdata/", "example.com - Google Chrome", "an error page")]
    [InlineData("chrome-error://chromewebdata/", "wikipedia.org - Google Chrome", "an error page")]
    public async Task A_page_of_the_browsers_own_is_left(string address, string title, string shown)
    {
        Opens(address, title);

        var proposal = await Session(new FakeChatClient(AboutWikipedia), UiKnowledge.Default, "chrome").WriteStepsAsync("Search for cats", Ct);

        proposal.Steps.Select(s => s.ToString()).ShouldBe(ToWikipedia);
        proposal.Note.ShouldBe($"Chrome shows {shown}, so VERA opens wikipedia.org first.");
    }

    // The model was told to go there itself, so the tester has to read why just the same. What it wrote for the site it hasn't seen is left out.
    [Theory]
    [InlineData("wikipedia.org", "the address bar", "enter", false)]
    [InlineData("https://www.wikipedia.org", "the URL bar", "enter", false)]
    [InlineData("https://en.wikipedia.org/wiki/Cat", "the address bar", "Enter", true)]
    public async Task Steps_that_already_go_there_say_why_and_end_there(string typed, string bar, string key, bool more)
    {
        Opens("https://google.com/");
        string[] steps = [$"type \"{typed}\" into {bar}", $"press {key}", "expect title contains \"cats\""];
        var reply = AboutWikipedia.Replace("\"checkedBy\": [2]", "\"checkedBy\": [3]", StringComparison.Ordinal)
            .Replace("click the search box\nexpect title contains \"cats\"", string.Join('\n', more ? [.. steps, "look again"] : steps), StringComparison.Ordinal);

        var proposal = await Session(new FakeChatClient(reply), UiKnowledge.Default, "chrome").WriteStepsAsync("Search for cats", Ct);

        proposal.Steps.Select(s => s.ToString()).ShouldBe(steps[..2]);
        proposal.More.ShouldBeTrue();
        proposal.Note.ShouldBe("Chrome shows google.com, so VERA opens wikipedia.org first.");
        proposal.Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBeEmpty();
    }

    // The test starts where it is, or only searches for the site.
    [Theory]
    [InlineData("press esc", "type \"wikipedia.org\" into the address bar", "press enter")]
    [InlineData("type \"wikipedia.org\" into the address bar", "press esc", "press enter")]
    [InlineData("type \"wikipedia.org\" into the search box", "press enter", "press tab")]
    public async Task Steps_that_go_there_later_or_otherwise_stay_as_they_are(params string[] steps)
    {
        Opens("https://google.com/");

        await StaysAsync(AboutWikipedia.Replace("click the search box", string.Join('\n', steps), StringComparison.Ordinal), steps: 4);
    }

    [Fact]
    public async Task On_the_right_site_nothing_is_said_about_steps_that_go_there()
    {
        Opens("https://en.wikipedia.org/wiki/Cat");

        await StaysAsync(AboutWikipedia.Replace("click the search box", "type \"wikipedia.org\" into the address bar\npress enter", StringComparison.Ordinal), steps: 3);
    }

    // The model's own steps ran, so it isn't told otherwise.
    [Fact]
    public async Task The_models_own_way_there_counts_as_its_own_steps()
    {
        OpensOnEnter("https://google.com/", "https://en.wikipedia.org/", "Wikipedia - cats");
        var client = new FakeChatClient(AboutWikipedia.Replace("click the search box\nexpect title contains \"cats\"", string.Join('\n', [.. ToWikipedia, "look again"]), StringComparison.Ordinal))
        {
            LaterReplies = [[TwoSteps]],
        };
        var session = Session(client, UiKnowledge.Default, "chrome");

        await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct);

        client.Calls[1][^1].Text.ShouldNotContain("none of them ran");
    }

    [Fact]
    public async Task Steps_that_type_something_else_are_replaced()
    {
        Opens("https://google.com/");
        var client = new FakeChatClient(AboutWikipedia.Replace("click the search box", "type \"emag.ro\" into the search box", StringComparison.Ordinal));

        (await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Search", Ct)).Steps.Select(s => s.ToString()).ShouldBe(ToWikipedia);
    }

    // Steps VERA can't use, twice: the model still said which site the test is about, and it writes the rest there.
    [Fact]
    public async Task A_site_is_opened_even_when_the_steps_cant_be_used()
    {
        Opens("https://google.com/");
        var client = new FakeChatClient(AboutWikipedia.Replace("click the search box", "go to wikipedia.org", StringComparison.Ordinal));

        var proposal = await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Search for cats", Ct);

        client.Calls.Count.ShouldBe(2);
        proposal.Problem.ShouldBeNull();
        proposal.Steps.Select(s => s.ToString()).ShouldBe(ToWikipedia);
        proposal.More.ShouldBeTrue();
        proposal.Note.ShouldBe("Chrome shows google.com, so VERA opens wikipedia.org first.");
        proposal.Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBeEmpty();
    }

    // What Gemini wrote after it asked where to type and was told "go directly to wikipedia", twice in a row: the whole test at once, with one mistake
    // corrected the second time.
    [Fact]
    public async Task An_answer_that_becomes_the_whole_test_at_once_gives_steps()
    {
        Opens("chrome://newtab/", "New Tab - Google Chrome");
        const string Asks = """<task>{ "goal": "Cats", "site": "wikipedia.org", "question": "Should I type into the address bar or the search field?" }</task>""";
        const string Understood = """<task>{ "goal": "Cats", "site": "wikipedia.org", "passesWhen": [{ "text": "The article has pictures", "checkedBy": [9] }], "question": null }</task>""";
        const string First = Understood + """

            I'll search.
            <steps>
            click address and search bar
            type wikipedia.org
            press enter
            look again
            click Search Wikipedia
            type pisici
            press enter
            click the first article link
            expect to see image
            </steps>
            """;
        const string Second = Understood + """

            I'll search.
            <steps>
            click address and search bar
            type "wikipedia.org" into address and search bar
            press enter
            look again
            click search wikipedia
            type "pisici" into search wikipedia
            press enter
            click the first search result
            expect to see image
            </steps>
            """;
        var session = Session(new FakeChatClient(Asks) { LaterReplies = [[First], [Second]] }, UiKnowledge.Default, "chrome");
        await session.WriteStepsAsync("caută pisici pe Wikipedia, deschide primul articol și verifică că are poze", Ct);

        var proposal = await session.WriteStepsAsync("go directly to wikipedia", Ct);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.Select(s => s.ToString()).ShouldBe(["type \"wikipedia.org\" into address and search bar", "press enter"]);
        proposal.Note.ShouldBe("Chrome shows an empty page, so VERA opens wikipedia.org first.");
        proposal.More.ShouldBeTrue();
        proposal.Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem().Checks.ShouldBeEmpty();
    }

    // The same in Computer vision, where VERA doesn't open the site by itself: Gemini corrected the quotes and forgot the place.
    [Fact]
    public async Task An_answer_about_a_page_read_off_a_picture_gives_steps()
    {
        OpensWithoutPage("Google - Google Chrome", new UiElement(1, VisionRoles.ReadText, "google.com", new ScreenRect(50, 10, 200, 20), true, "line", "google.com", ElementSource.Vision));
        const string Asks = """<task>{ "goal": "Cats", "site": "wikipedia.org", "question": "Should I search on Google or go directly to Wikipedia?" }</task>""";
        const string Steps = "Sure.\n<steps>\nclick address bar\ntype {0}\npress enter\nlook again\nclick search on Wikipedia\ntype \"pisici\"\n</steps>";
        var client = new FakeChatClient(Asks)
        {
            LaterReplies = [[Steps.Replace("{0}", "wikipedia.org", StringComparison.Ordinal)], [Steps.Replace("{0}", "\"wikipedia.org\"", StringComparison.Ordinal)]],
        };
        var session = Session(client, UiKnowledge.Default, "chrome");
        await session.WriteStepsAsync("caută pisici pe Wikipedia, deschide primul articol și verifică că are poze", Ct);

        var proposal = await session.WriteStepsAsync("go directly to wikipedia", Ct);

        proposal.Problem.ShouldBeNull();
        proposal.Steps.Select(s => s.ToString()).ShouldBe(["type \"wikipedia.org\" into address bar", "press enter"]);
        proposal.More.ShouldBeTrue();
    }

    // Also in Computer vision, where only the model knows that another page is open. It wrote the whole test for a page it never saw, and counted its
    // check wrong, so the test could never pass: on the site it is asked for the checks again.
    [Fact]
    public async Task Steps_after_opening_a_site_wait_until_its_page_was_seen()
    {
        OpensWithoutPage("Google - Google Chrome", new UiElement(1, VisionRoles.ReadText, "google.com", new ScreenRect(50, 10, 200, 20), true, "line", "google.com", ElementSource.Vision));
        const string Reply = """
            <task>{ "goal": "g", "site": "wikipedia.org", "passesWhen": [{ "text": "The first article has pictures", "checkedBy": [5] }] }</task>
            I will search.
            <steps>
            click address bar
            type "https://ro.wikipedia.org"
            press enter
            click "Caută"
            type "pisici"
            press enter
            click the first article
            expect to see pictures
            </steps>
            """;

        var proposal = await Session(new FakeChatClient(Reply), UiKnowledge.Default, "chrome").WriteStepsAsync("Search for cats", Ct);

        proposal.Steps.Select(s => s.ToString()).ShouldBe(["type \"https://ro.wikipedia.org\" into address bar", "press enter"]);
        proposal.More.ShouldBeTrue();
        proposal.Note.ShouldBeNull();
        proposal.Sheet.ShouldNotBeNull().Unchecked([]).ShouldBe(["The first article has pictures"]);
    }

    [Fact]
    public async Task Next_steps_that_cant_be_used_add_nothing_to_what_has_to_be_true()
    {
        var client = new FakeChatClient(LooksAgain) { LaterReplies = [[Sheet("g", ("Dogs are shown", "1")) + Unusable]] };
        var session = Session(client);

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)) with { Sheet = Sheeted(("The cats are shown", null)) }, _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Sheet.ShouldNotBeNull().PassesWhen.Select(c => c.Text).ShouldBe(["The cats are shown"]);
    }

    [Fact]
    public async Task Steps_that_cant_be_used_on_the_right_site_are_still_a_problem()
    {
        Opens("https://en.wikipedia.org/wiki/Cat");
        var client = new FakeChatClient(AboutWikipedia.Replace("click the search box", "go to wikipedia.org", StringComparison.Ordinal));

        var proposal = await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Search for cats", Ct);

        proposal.Problem.ShouldNotBeNull().ShouldContain("go to wikipedia.org");
        proposal.Steps.ShouldBeEmpty();
    }

    [Fact]
    public async Task In_another_app_nothing_is_added()
    {
        Opens("https://google.com/");

        await StaysAsync(AboutWikipedia, "Notepad.exe");
    }

    [Fact]
    public async Task A_test_about_no_site_stays_where_it_is()
    {
        Opens("https://google.com/");

        await StaysAsync(AboutWikipedia.Replace("\"wikipedia.org\"", "null", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_question_is_still_a_question()
    {
        Opens("https://google.com/");
        var client = new FakeChatClient("""<task>{ "goal": "g", "site": "wikipedia.org", "question": "Search for what?" }</task>""");

        var proposal = await Session(client, UiKnowledge.Default, "chrome").WriteStepsAsync("Search", Ct);

        proposal.Steps.ShouldBeEmpty();
        proposal.Text.ShouldBe("Search for what?");
        proposal.Note.ShouldBeNull();
    }

    [Fact]
    public async Task The_checks_are_asked_for_on_the_new_page()
    {
        OpensOnEnter("https://google.com/", "https://en.wikipedia.org/", "Wikipedia - cats");
        const string OnWikipedia =
            """<task>{ "goal": "Something else", "passesWhen": [{ "text": "The cats are shown", "checkedBy": [2] }] }</task>"""
            + "\nNow.\n<steps>\npress tab\nexpect title contains \"cats\"\n</steps>";
        var client = new FakeChatClient(AboutWikipedia) { LaterReplies = [[OnWikipedia]] };
        var session = Session(client, UiKnowledge.Default, "chrome");

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct);

        var asked = client.Calls[1][^1].Text;
        asked.ShouldStartWith(ChatSession.NextBatchRequest);
        asked.ShouldContain("Still to check: [\"The cats are shown.\"]");

        // The steps the model remembers never ran, and what was typed isn't in what it is told about the run.
        asked.ShouldContain("VERA typed wikipedia.org into the address bar instead of the steps you wrote: none of them ran.");
        client.Calls[1][0].Text.ShouldContain("Wikipedia - cats");

        result.Verdict.ShouldBe(Verdict.Passed, result.Problem);
        result.Steps.Select(s => s.Step.ToString()).ShouldBe([.. ToWikipedia, "press tab", "expect title contains \"cats\""]);
        var sheet = result.Sheet.ShouldNotBeNull();
        (sheet.Goal, sheet.StartsFrom, sheet.Site).ShouldBe(("Cats are found", "Wikipedia is open", "wikipedia.org"));
        sheet.Assumed.ShouldBe(["In English"]);
        sheet.PassesWhen.ShouldHaveSingleItem().Checks.ShouldBe(["expect title contains \"cats\""]);
    }

    [Fact]
    public async Task The_site_is_opened_once()
    {
        // Wikipedia sends to a page where one signs in; the test goes on there.
        OpensOnEnter("https://google.com/", "https://login.example.com/");
        const string Next = "Next.\n<steps>\npress tab\nlook again\n</steps>";
        var client = new FakeChatClient(AboutWikipedia) { LaterReplies = [[Next], [TwoSteps]] };
        var session = Session(client, UiKnowledge.Default, "chrome");

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct);

        result.Steps.Select(s => s.Step.ToString()).ShouldBe([.. ToWikipedia, "press tab", "press enter", "expect title contains \"cats\""]);
        client.Calls[2][^1].Text.ShouldNotContain("instead of the steps you wrote");

        // Every part of the test knows the site.
        result.Steps[2].Result!.Parts![0].ShouldBe(new StepPart(StepPartKind.Page, PartState.NotSure, "login.example.com, not wikipedia.org"));
        result.Steps[4].Result!.Parts![0].State.ShouldBe(PartState.NotSure);
    }

    [Fact]
    public async Task A_site_that_doesnt_open_ends_the_test()
    {
        OpensOnEnter("https://google.com/", "chrome://newtab/", "New Tab");
        var client = new FakeChatClient(AboutWikipedia);
        var session = Session(client, UiKnowledge.Default, "chrome");

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("VERA couldn't get to wikipedia.org. It is still on an empty page.");
        result.Unfinished.ShouldBeTrue();
        client.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_new_tab_that_stays_ends_the_test()
    {
        OpensOnEnter("chrome://newtab/", "chrome://newtab/");
        var client = new FakeChatClient(AboutWikipedia);
        var session = Session(client, UiKnowledge.Default, "chrome");

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("VERA couldn't get to wikipedia.org. It is still on an empty page.");
        client.Calls.Count.ShouldBe(1);
    }

    // The steps of the first run are only the address: the model still has to write the test.
    [Fact]
    public async Task Run_again_after_the_site_didnt_open_writes_the_rest()
    {
        OpensOnEnter("https://google.com/", "chrome://newtab/", "New Tab");
        var client = new FakeChatClient(AboutWikipedia) { LaterReplies = [[TwoSteps]] };
        var session = Session(client, UiKnowledge.Default, "chrome");
        var plan = Plan(await session.WriteStepsAsync("Search for cats", Ct));
        var first = await session.RunAsync(plan, _screen, false, Ct);
        OpensOnEnter("https://google.com/", "https://en.wikipedia.org/", "Wikipedia - cats");

        var again = await session.RunAsync(new TestPlan([.. first.Steps.Select(s => s.Step)], first.Unfinished, ProposedByVera: true, first.Sheet), _screen, false, Ct);

        again.Steps.Select(s => s.Step.ToString()).ShouldBe([.. ToWikipedia, "press enter", "expect title contains \"cats\""]);
        again.Unfinished.ShouldBeFalse();
        client.Calls[1][^1].Text.ShouldContain("none of them ran");
        client.Calls[1][^1].Text.ShouldContain("Still to check: [\"The cats are shown.\"]");
    }

    [Theory]
    [InlineData("Next.\n<steps>\nexpect title contains \"dogs\"\nlook again\n</steps>", true)]
    [InlineData("I don't know how to go on.", true)]
    [InlineData(WrongTitle, false)]
    [InlineData(TwoSteps, false)]
    public async Task A_test_is_unfinished_while_there_are_steps_to_write(string next, bool unfinished)
    {
        var session = Session(new FakeChatClient(LooksAgain) { LaterReplies = [[next]] });

        (await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, false, Ct)).Unfinished.ShouldBe(unfinished);
    }

    [Fact]
    public async Task A_test_whose_only_steps_stop_isnt_unfinished() =>
        (await Session(new FakeChatClient()).RunAsync(Plan("expect title contains \"dogs\"", "press enter"), _screen, true, Ct)).Unfinished.ShouldBeFalse();

    // Its last steps are written and part of the test, also when they couldn't start.
    [Fact]
    public async Task Last_steps_that_cant_start_leave_nothing_to_write()
    {
        var session = Session(new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] });
        var plan = Plan(await session.WriteStepsAsync("Search for cats", Ct));
        _screen.WhenMore = () => _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is closed."));

        var result = await session.RunAsync(plan, _screen, false, Ct);

        result.Problem.ShouldBe("The app is closed.");
        result.Steps.Count.ShouldBe(3);
        result.Unfinished.ShouldBeFalse();
    }

    // A secret that was typed is hidden in a saved sheet, also in its site.
    [Theory]
    [InlineData("\u2022\u2022\u2022\u2022.org")]
    [InlineData("not a site")]
    public async Task A_saved_site_that_is_none_says_nothing(string site)
    {
        Opens("https://google.com/");
        var sheet = Sheeted(("The title says cats", "expect title contains \"cats\"")) with { Site = site };

        var result = await Session(new FakeChatClient(), UiKnowledge.Default, "chrome").RunAsync(Plan("expect title contains \"cats\"") with { Sheet = sheet }, _screen, false, Ct);

        result.Steps[0].Result!.Parts![0].ShouldBe(new StepPart(StepPartKind.Page, PartState.Done, "google.com"));
    }

    private const string MissesAButton = "<steps>\npress tab\nclick the cat button\npress down\nexpect title contains \"cats\"\n</steps>";
    private const string AnotherWay = "Another way.\n<steps>\npress f3\nexpect title contains \"cats\"\n</steps>";

    [Fact]
    public async Task A_missing_button_gets_another_way_and_is_still_shown_in_the_result()
    {
        FindsNothing();
        var client = new FakeChatClient(Sheet("g", ("It says cats", "4")) + MissesAButton) { LaterReplies = [[Sheet("g", ("It says cats", "2")) + AnotherWay]] };
        var session = Session(client, UiKnowledge.Default);
        var plan = Plan(await session.WriteStepsAsync("Search for cats", Ct));

        var result = await session.RunAsync(plan, _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Passed, result.Problem);
        result.Problem.ShouldBeNull();
        result.Steps.Select(s => (s.Step.ToString(), s.Result!.Number, s.Result.Outcome, s.Replaced)).ShouldBe([
            ("press tab", 1, StepOutcome.Done, false), ("click the cat button", 2, StepOutcome.NotDone, true),
            ("press f3", 3, StepOutcome.Done, false), ("expect title contains \"cats\"", 4, StepOutcome.Done, false)]);
        result.Steps.Select(s => s.Result!.Detour).ShouldBe([null, null, "Step 2 couldn't be done, so VERA tried another way.", null]);
        _screen.Finished.Select(s => (s.Number, s.Detour is not null)).ShouldBe([(1, false), (2, false), (3, true), (4, false)]);
        _screen.Replaced.ShouldBe([2]);
        _screen.More.Count.ShouldBe(2);
        _screen.Looked.ShouldBe(1);
        var asked = client.Calls[^1][^1].Text;
        asked.ShouldStartWith("This step couldn't be done: click the cat button. The steps before it are done.");
        asked.ShouldContain("If there is no other way, write no steps.");
        asked.ShouldContain("Still to check: [\"It says cats\"]");
    }

    [Theory]
    [InlineData("There is no other way.")]
    [InlineData("<steps>\ndance\n</steps>")]
    [InlineData("<steps>\nclick the cat button\nexpect title contains \"cats\"\n</steps>")] // The same again.
    [InlineData(null)] // The model can't be reached.
    public async Task Without_new_steps_the_first_problem_is_told(string? reply)
    {
        FindsNothing();
        var client = new FakeChatClient(MissesAButton) { LaterReplies = [[reply ?? ""], [reply ?? ""]], LaterFailure = reply is null ? new HttpRequestException("No connection") : null, FailAfterCalls = 1 };
        var session = Session(client);
        var plan = Plan(await session.WriteStepsAsync("Search for cats", Ct));

        var result = await session.RunAsync(plan, _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldNotBeNull().ShouldStartWith("I can't find \"the cat button\" on this screen.");
        result.Steps.Count.ShouldBe(4);
        result.Steps.ShouldAllBe(s => !s.Replaced);
        _screen.Replaced.ShouldBeEmpty();
    }

    [Fact]
    public async Task Steps_the_tester_changed_get_no_other_way()
    {
        FindsNothing();
        var client = new FakeChatClient(MissesAButton) { LaterReplies = [[AnotherWay]] };
        var session = Session(client);
        var plan = Plan(await session.WriteStepsAsync("Search for cats", Ct)) with { ProposedByVera = false };

        (await session.RunAsync(plan, _screen, true, Ct)).Verdict.ShouldBe(Verdict.Inconclusive);

        client.Calls.Count.ShouldBe(1);
    }

    // Without a check the new steps would pass whatever the app did.
    [Fact]
    public async Task Another_way_that_checks_nothing_isnt_taken()
    {
        FindsNothing();
        var client = new FakeChatClient(MissesAButton) { LaterReplies = [["<steps>\npress f3\n</steps>"]] };
        var session = Session(client);

        var result = await session.RunAsync(Plan(await session.WriteStepsAsync("Search for cats", Ct)), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.Count.ShouldBe(4);
    }

    // The window has a button, but the model finds nothing.
    private void FindsNothing()
    {
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window, new UiElement(1, "Button", "Dogs", new ScreenRect(10, 10, 60, 20), true, "dogs")], Png(), []));
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "There is none."));
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    // A browser on Windows, where the page gives its own address; null gives none, and the bar shows none either.
    private static ScreenState Browser(string? address, string title = "Shop - cats", string inBar = "") => new(
        title,
        [
            new(0, "Window", title, new ScreenRect(0, 0, 400, 300), true, "window"),
            new(1, "Edit", "Address and search bar", new ScreenRect(50, 10, 200, 20), true, "bar", inBar),
            new(2, "Document", "Page", new ScreenRect(0, 60, 400, 240), true, "page", address),
        ],
        Png(), []);

    private void Opens(string? address, string title = "Shop - cats") =>
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Browser(address, title));

    // A browser whose page isn't listed: on a Mac, or read as a picture.
    private void OpensWithoutPage(string title, UiElement atTop) => _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>())
        .Returns(new ScreenState(title, [new(0, "Window", title, new ScreenRect(0, 0, 400, 300), true, "window"), atTop], Png(), []));

    private static UiElement MacBar(string address) => new(1, "Edit", "Address and search bar", new ScreenRect(50, 10, 200, 20), true, "bar", address);

    // One address at first, a new tab the site's address is typed into, and another address after enter.
    private void OpensOnEnter(string before, string after, string title = "Shop - cats")
    {
        var (hasTab, typed, entered) = (false, "", false);
        _adapter.PressKeyAsync("ctrl+t", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(hasTab = true));
        _adapter.TypeAtFocusAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(typed = call.ArgAt<string>(0)));
        _adapter.PressKeyAsync("enter", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(entered = true));
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            entered ? Browser(after, title) : hasTab ? Browser("chrome://newtab/", "New Tab", typed) : Browser(before, inBar: typed));
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "Found it"));
    }

    // The model's own steps are what the tester gets.
    private async Task StaysAsync(string reply, string program = "chrome.exe", int steps = 2)
    {
        var proposal = await Session(new FakeChatClient(reply), UiKnowledge.Default, program).WriteStepsAsync("Search for cats", Ct);

        proposal.Steps.Count.ShouldBe(steps);
        proposal.Steps[^1].ToString().ShouldBe("expect title contains \"cats\"");
        proposal.More.ShouldBeFalse();
        proposal.Note.ShouldBeNull();
        proposal.Sheet.ShouldNotBeNull().PassesWhen.ShouldHaveSingleItem();
    }

    // What VERA says about steps it can't use when it didn't ask for a sheet.
    private static string RefusedNote() =>
        $"VERA can't use those steps: {StepProposal.Read(Unusable, []).Problem} Write the whole reply again with that corrected: one short sentence, then the steps. "
        + "If it can't be done with the step forms you know, say so without steps.";

    // A sheet with conditions, each checked by one step or by none.
    private static TaskSheet Sheeted(params (string Text, string? Check)[] conditions) =>
        new("g", null, [.. conditions.Select(c => new PassCondition(c.Text, c.Check is null ? [] : [c.Check]))], []);

    private static string Sheet(string goal, params (string Text, string CheckedBy)[] conditions)
    {
        var list = string.Join(',', conditions.Select(c => $$"""{ "text": "{{c.Text}}", "checkedBy": [{{c.CheckedBy}}] }"""));
        return $$"""<task>{ "goal": "{{goal}}", "passesWhen": [{{list}}] }</task>""" + "\n";
    }

    private static TestPlan Plan(StepProposal proposal) => new(proposal.Steps, proposal.More, ProposedByVera: true, proposal.Sheet);

    private TestSession Session(IChatClient client, UiKnowledge? knowledge = null, string program = "Shop")
    {
        var chat = new ChatSession(client, new LlmProfile { Provider = "Ollama", DisplayName = "Local", Model = "m" }, Substitute.For<IConnectionChecker>(), Substitute.For<IFileReader>());
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, knowledge: knowledge);
        return new TestSession(chat, new ChatAppContextReader(_ => _adapter, _apps), runner, new RunningAppInfo(1234, program, "Shop - cats"), Model, [], knowledge: knowledge);
    }

    private static TestPlan Plan(params string[] steps) => new([.. steps.Select(s => StepParser.Parse(s)!)], LookAgain: false, ProposedByVera: true);

    private static byte[] Png()
    {
        using var bitmap = new SkiaSharp.SKBitmap(400, 300);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class Screen : ITestScreen
    {
        public List<StepActivity> Activities { get; } = [];

        public List<StepResult> Finished { get; } = [];

        public List<string> More { get; } = [];

        public List<string> Questions { get; } = [];

        public int Looked { get; private set; }

        public bool Answer { get; set; } = true;

        void ITestScreen.Activity(StepActivity activity) => Activities.Add(activity);

        void ITestScreen.Finished(StepResult result) => Finished.Add(result);

        public void LookingAgain() => Looked++;

        public List<int> Replaced { get; } = [];

        public void AnotherWay(int failed) => Replaced.Add(failed);

        public Action? WhenMore { get; set; }

        public void MoreSteps(IReadOnlyList<StepCommand> steps)
        {
            More.AddRange(steps.Select(s => s.ToString()!));
            WhenMore?.Invoke();
        }

        public Task<bool> AskAsync(string question, CancellationToken ct)
        {
            Questions.Add(question);
            return Task.FromResult(Answer);
        }
    }
}
