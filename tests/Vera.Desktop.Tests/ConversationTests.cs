using Vera.Application;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

public sealed class ConversationTests : IDisposable
{
    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public ConversationTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task Everything_said_is_kept_with_the_result()
    {
        var replies = new Queue<StepProposal>([
            new StepProposal("Which document?", []), new StepProposal("I'll use the open one.", FakeSession.Steps("click Insert", "expect the rectangle"))]);
        _vera.Session.Write = (_, _) => Task.FromResult(replies.Dequeue());
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            await screen.AskAsync("Go ahead?", ct);
            screen.MoreSteps(FakeSession.Steps("click Shapes"));
            return FakeSession.Passed(plan);
        };
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = "Insert a rectangle";
        await write.MakeStepsCommand.RunAsync();
        write.Text = "Insert a rectangle in the open document";
        await write.MakeStepsCommand.RunAsync();
        await ((StepsViewModel)_app.Page!).RunCommand.RunAsync();
        await FlowTests.Until(() => _app.HasQuestion);
        await _app.Question!.YesCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        var saved = _vera.Past.List().ShouldHaveSingleItem();
        saved.Talk!.Select(t => (t.ByVera, t.Text)).ShouldBe([
            (false, "Insert a rectangle"),
            (true, "Which document?"),
            (false, "Insert a rectangle in the open document"),
            (true, "I'll use the open one.\n1. click Insert\n2. expect the rectangle"),
            (false, "Run the test."),
            (true, "Go ahead?"),
            (false, "Yes."),
            (true, "I looked at the app again. The next steps:\n1. click Shapes"),
            (true, "Passed. Word did what you expected."),
        ]);

        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].OpenCommand.RunAsync();
        var result = (ResultViewModel)_app.Page!;
        result.HasTalk.ShouldBeTrue();
        await result.TalkCommand.RunAsync();
        result.ShowsTalk.ShouldBeTrue();
    }

    [Fact]
    public async Task Running_again_goes_on_with_the_same_conversation_and_another_test_starts_a_new_one()
    {
        _app.RunTest(_vera.Session, "Insert", new TestPlan(FakeSession.Steps("click Insert"), false, true));
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].AgainCommand.RunAsync();
        var steps = (StepsViewModel)_app.Page!;
        steps.Steps[0].Text = "click Shapes";
        await steps.RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        _vera.Past.List().Count.ShouldBe(2);
        _app.Talk.Lines.Select(t => t.Text).ShouldBe([
            "Passed. Word did what you expected.", "I changed the steps. Run these:\n1. click Shapes", "Passed. Word did what you expected."]);

        await _app.WriteTestAsync(FakeVera.Word);
        _app.Talk.Lines.ShouldBeEmpty();
    }

    [Fact]
    public void Changed_is_raised_once_per_line()
    {
        var talk = new Conversation();
        var seen = new List<int>();
        // Reading from another thread here would hang if the lock were still held.
        talk.Changed += (_, _) => seen.Add(Task.Run(() => talk.Lines.Count).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult());

        talk.Tester("check it");
        talk.Vera("Which document?");

        seen.ShouldBe([1, 2]);
    }

    [Fact]
    public async Task The_question_and_the_answer_are_shown_while_writing()
    {
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document?", []));
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.HasTalk.ShouldBeFalse();
        var raised = new List<string?>();
        write.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        write.Text = "check it";
        await write.MakeStepsCommand.RunAsync();
        write.Talk.Select(l => (l.ByVera, l.Text)).ShouldBe([(false, "check it"), (true, "Which document?")]);
        write.HasTalk.ShouldBeTrue();
        raised.ShouldContain(nameof(WriteTestViewModel.Talk));
        raised.ShouldContain(nameof(WriteTestViewModel.HasTalk));

        // The last line says it, so the card doesn't say it again.
        write.Answer.ShouldBe("Which document?");
        write.ShowsAnswer.ShouldBeFalse();
    }

    [Fact]
    public async Task An_error_is_not_shown_twice_but_one_that_was_not_said_is()
    {
        _vera.Session.Write = (_, _) => throw new InvalidOperationException("broke");
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = "check it";
        await write.MakeStepsCommand.RunAsync();
        write.ShowsError.ShouldBeFalse();

        write.Text = "";
        await write.MakeStepsCommand.RunAsync();
        write.ShowsError.ShouldBeTrue();
    }

    [Fact]
    public async Task After_new_settings_and_after_Back_from_the_steps_the_conversation_is_still_there()
    {
        var replies = new Queue<StepProposal>([new StepProposal("Which document?", []), new StepProposal("Fine.", FakeSession.Steps("click Insert"))]);
        _vera.Session.Write = (_, _) => Task.FromResult(replies.Dequeue());
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = "check it";
        await write.MakeStepsCommand.RunAsync();

        await _app.SettingsCommand.RunAsync();
        _vera.Settings = new UserSettings(SelectedProfile: "local");
        await _app.TestCommand.RunAsync();
        var again = (WriteTestViewModel)_app.Page!;
        again.ShouldNotBeSameAs(write);
        again.Talk.Count.ShouldBe(2);
        await again.MakeStepsCommand.RunAsync();
        await ((StepsViewModel)_app.Page!).BackCommand.RunAsync();

        ((WriteTestViewModel)_app.Page!).Talk.Count.ShouldBe(4);
    }
}
