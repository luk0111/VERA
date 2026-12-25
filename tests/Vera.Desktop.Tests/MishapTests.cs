using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>What goes wrong around a test: slow answers, apps that close, errors nobody expected.</summary>
public sealed class MishapTests : IDisposable
{
    private static readonly RunningAppInfo WordAgain = FakeVera.Word with { ProcessId = 99 };

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public MishapTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task A_first_check_that_answers_late_never_takes_the_tester_away()
    {
        var slow = new TaskCompletionSource<ConnectionStatus>();
        _vera.Check = () => slow.Task;
        var starting = _app.StartAsync();
        var setup = (SetupViewModel)_app.Page!;
        _vera.Check = null;
        await setup.CheckCommand.RunAsync();
        await setup.StartCommand.RunAsync();
        await _app.WriteTestAsync(FakeVera.Word);
        var write = _app.Page;

        slow.SetResult(_vera.Status);
        await starting;

        _app.Page.ShouldBeSameAs(write);
    }

    [Fact]
    public async Task Fixing_the_key_goes_on_with_the_test_that_was_being_written()
    {
        await _app.StartAsync();
        await _app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)_app.Page!).Text = "insert a rectangle";
        await _app.SettingsCommand.RunAsync();
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unauthorized, "Add your Gemini key.");
        await ((SettingsViewModel)_app.Page!).Setup.CheckCommand.RunAsync();
        await _app.TestCommand.RunAsync();
        var setup = _app.Page.ShouldBeOfType<SetupViewModel>();

        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Connected, "");
        await setup.CheckCommand.RunAsync();
        await setup.StartCommand.RunAsync();

        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe("insert a rectangle");
    }

    [Fact]
    public async Task A_run_that_breaks_still_ends_with_a_result()
    {
        _vera.Session.Run = (_, _, _) => throw new InvalidOperationException("The screen went away.");

        _app.RunTest(_vera.Session, "insert", Plan());

        await FlowTests.Until(() => _app.Page is ResultViewModel);
        var result = (ResultViewModel)_app.Page!;
        result.Ending.ShouldBe(Ending.Unfinished);
        result.Details.ShouldContain("The screen went away.");
        result.Steps.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Run_again_finds_an_app_that_was_closed_and_opened_again()
    {
        _app.RunTest(_vera.Session, "insert", Plan());
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        var first = _app.Page;
        _vera.Running[0] = WordAgain;

        await ((ResultViewModel)first!).RunAgainCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel && _app.Page != first);

        _vera.Session.Plans.Count.ShouldBe(1);
        _vera.Reopened!.Plans.Count.ShouldBe(1);
        _vera.LastOpened.ShouldBe(WordAgain);
    }

    [Fact]
    public async Task Steps_run_in_an_app_that_was_closed_and_opened_again()
    {
        _app.Show(new StepsViewModel(_app, _vera.Session, "insert", Plan()));
        _vera.Running[0] = WordAgain;

        await ((StepsViewModel)_app.Page!).RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        _vera.Session.Plans.ShouldBeEmpty();
        _vera.Reopened!.Plans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Steps_are_written_for_an_app_that_was_closed_and_opened_again()
    {
        await _app.WriteTestAsync(FakeVera.Word);
        _vera.Running[0] = WordAgain;
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = "insert a rectangle";

        await write.MakeStepsCommand.RunAsync();

        _app.Page.ShouldBeOfType<StepsViewModel>();
        _vera.Session.Asked.ShouldBeEmpty();
        _vera.Reopened!.Asked.ShouldBe(["insert a rectangle"]);
    }

    [Fact]
    public async Task Steps_that_go_on_are_written_again_when_the_app_was_opened_again()
    {
        _app.Show(new StepsViewModel(_app, _vera.Session, "insert", Plan() with { LookAgain = true }));
        _vera.Running[0] = WordAgain;

        await ((StepsViewModel)_app.Page!).RunCommand.RunAsync();

        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text.ShouldBe("insert");
        write.Answer.ShouldBe("Word was closed and opened again, so VERA has to write the steps again.");
    }

    // Its own process is still there, so another window of the same app is never taken by mistake.
    [Fact]
    public async Task An_app_that_is_still_open_is_not_opened_again()
    {
        _vera.Running.Insert(0, WordAgain);
        _app.Show(new StepsViewModel(_app, _vera.Session, "insert", Plan()));

        await ((StepsViewModel)_app.Page!).RunCommand.RunAsync();
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        _vera.Session.Plans.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_button_that_fails_says_so_and_works_again()
    {
        var errors = new List<Exception>();
        void Heard(Exception e) => errors.Add(e);
        Unwatched.Failed += Heard;
        try
        {
            var fails = true;
            var command = new Command(() => fails ? Task.FromException(new InvalidOperationException("The button broke.")) : Task.CompletedTask);

            command.Execute();

            await FlowTests.Until(() => errors.Any(e => e.Message == "The button broke."));
            command.CanExecute().ShouldBeTrue();
            fails = false;
            await command.RunAsync();
        }
        finally
        {
            Unwatched.Failed -= Heard;
        }
    }

    [Fact]
    public async Task What_went_wrong_is_told_with_one_button()
    {
        var telling = _app.TellAsync(new InvalidOperationException("The button broke."));

        _app.Question!.Text.ShouldBe("Something went wrong: The button broke.");
        _app.Question.Yes.ShouldBeNull();
        await _app.Question.NoCommand.RunAsync();
        await telling;
        _app.HasQuestion.ShouldBeFalse();
    }

    // A test may be waiting for its answer: taking the question away would leave it waiting forever.
    [Fact]
    public async Task What_went_wrong_waits_for_an_open_question()
    {
        var asking = _app.AskAsync("Delete it?", ct: TestContext.Current.CancellationToken);

        var telling = _app.TellAsync(new InvalidOperationException("The button broke."));

        _app.Question!.Text.ShouldBe("Delete it?");
        await _app.Question.YesCommand.RunAsync();
        (await asking).ShouldBeTrue();
        await FlowTests.Until(() => _app.Question?.Text.StartsWith("Something went wrong", StringComparison.Ordinal) == true);
        _app.Question!.Close(false);
        await telling;
    }

    [Fact]
    public void What_went_wrong_is_also_written_down()
    {
        var file = Path.Combine(_vera.FolderPath, "logs", "errors.log");

        ErrorLog.Write(file, new InvalidOperationException("The first."));
        ErrorLog.Write(file, new InvalidOperationException("The second."));

        var text = File.ReadAllText(file);
        text.ShouldContain("InvalidOperationException: The first.");
        text.ShouldContain("The second.");
    }

    private static TestPlan Plan() => new(FakeSession.Steps("click Insert", "expect the rectangle"), LookAgain: false, ProposedByVera: true);
}
