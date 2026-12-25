using System.Windows.Input;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>What a press on the floating icon opens.</summary>
public sealed class FromIconTests : IAsyncLifetime
{
    private static readonly RunningAppInfo Other = new(8, "opera.exe", "Cats");

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public FromIconTests() => _app = _vera.NewApp();

    public async ValueTask InitializeAsync() => await _app.StartAsync();

    public ValueTask DisposeAsync()
    {
        _vera.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task The_app_in_front_is_ready_to_test()
    {
        await _app.OpenFromIconAsync(FakeVera.Word);

        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(FakeVera.Word);
        _vera.Session.Asked.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_one_the_apps_are_listed()
    {
        await _app.OpenFromIconAsync(null);

        _app.Page.ShouldBeOfType<PickAppViewModel>();
    }

    [Fact]
    public async Task Half_written_text_stays_and_the_other_app_is_offered()
    {
        var write = await WritingAsync("half");

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeSameAs(write);
        write.Text.ShouldBe("half");
        _app.OfferText.ShouldBe($"Test {Words.AppName("opera.exe")} instead");
        var taking = _app.TakeOfferCommand.RunAsync();
        _app.Question!.Close(Reply.No);
        await taking;
        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(Other);
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task An_empty_page_changes_to_the_new_app()
    {
        await _app.OpenFromIconAsync(FakeVera.Word);

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(Other);
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task Steps_not_run_yet_stay()
    {
        var steps = await StepsAsync();

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeSameAs(steps);
        _app.OfferText.ShouldBe($"Test {Words.AppName("opera.exe")} instead");
        var taking = _app.TakeOfferCommand.RunAsync();
        _app.Question!.Close(Reply.No);
        await taking;
        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(Other);
        _app.Offer.ShouldBeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("half")]
    public async Task The_same_app_keeps_its_page(string text)
    {
        var write = await WritingAsync(text);

        // Another title is still the same window.
        await _app.OpenFromIconAsync(FakeVera.Word with { WindowTitle = "Document2" });

        _app.Page.ShouldBeSameAs(write);
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task The_same_app_again_takes_the_offer_away()
    {
        await WritingAsync("half");
        await _app.OpenFromIconAsync(Other);

        await _app.OpenFromIconAsync(FakeVera.Word);

        _app.Offer.ShouldBeNull();
        _app.OfferText.ShouldBeNull();
    }

    [Theory]
    [InlineData("front")]
    [InlineData("past")]
    [InlineData("settings")]
    public async Task A_test_left_behind_is_gone_on_with(string from)
    {
        var write = await WritingAsync("half");
        var leave = from switch { "front" => _app.HomeCommand, "past" => _app.PastCommand, _ => _app.SettingsCommand };
        await leave.RunAsync();

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeSameAs(write);
        _app.Offer.ShouldBe(Other);
    }

    [Fact]
    public async Task A_test_left_behind_is_gone_on_with_the_new_model()
    {
        await WritingAsync("half");
        await _app.SettingsCommand.RunAsync();
        _vera.Settings = _vera.Settings with { SelectedProfile = FakeVera.Local.ProfileName };
        var opened = _vera.Opened;

        await _app.OpenFromIconAsync(FakeVera.Word);

        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe("half");
        _vera.Opened.ShouldBe(opened + 1);
    }

    [Fact]
    public async Task After_a_result_the_app_in_front_is_next()
    {
        _app.RunTest(_vera.Session, "insert", new TestPlan(FakeSession.Steps("click Insert"), LookAgain: false, ProposedByVera: true));
        await FlowTests.Until(() => _app.Page is ResultViewModel);

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(Other);
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task Setup_stays_until_VERA_is_ready()
    {
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unreachable, "Start Ollama.");
        var app = _vera.NewApp();
        await app.StartAsync();
        var setup = app.Page.ShouldBeOfType<SetupViewModel>();

        await app.OpenFromIconAsync(FakeVera.Word);

        app.Page.ShouldBeSameAs(setup);
    }

    [Theory]
    [InlineData("")]
    [InlineData("half")]
    public async Task A_model_that_does_not_work_is_set_up_first(string text)
    {
        await WritingAsync(text);
        await _app.SettingsCommand.RunAsync();
        var settings = (SettingsViewModel)_app.Page!;
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unauthorized, "Add your Gemini key.");
        await settings.Setup.CheckCommand.RunAsync();

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeSameAs(settings.Setup);
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task A_running_test_is_left_alone()
    {
        var end = new TaskCompletionSource<TestResult>();
        _vera.Session.Run = (_, _, _) => end.Task;
        var plan = new TestPlan(FakeSession.Steps("click Insert"), LookAgain: false, ProposedByVera: true);
        _app.RunTest(_vera.Session, "insert", plan);
        var run = _app.Page;

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeSameAs(run);
        end.SetResult(FakeSession.Passed(plan));
        await FlowTests.Until(() => _app.Page is ResultViewModel);
    }

    [Fact]
    public async Task While_the_steps_are_written_nothing_changes()
    {
        var reply = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => reply.Task;
        var write = await WritingAsync("insert a rectangle");
        await _app.OpenFromIconAsync(Other);
        var making = write.MakeStepsCommand.RunAsync();

        await _app.OpenFromIconAsync(null);

        _app.Page.ShouldBeSameAs(write);
        _app.TakeOfferCommand.CanExecute().ShouldBeFalse();
        reply.SetResult(new StepProposal("", FakeSession.Steps("click Insert")));
        await making;
        _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    [Fact]
    public async Task An_app_closed_meanwhile_leaves_the_list_of_apps()
    {
        _vera.Running.Remove(Other);

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeOfType<PickAppViewModel>().Notice.ShouldBe($"{Words.AppName("opera.exe")} isn't open any more.");
        _vera.Opened.ShouldBe(0);
    }

    [Fact]
    public async Task An_offered_app_closed_meanwhile_leaves_the_text()
    {
        var write = await WritingAsync("half");
        await _app.OpenFromIconAsync(Other);
        _vera.Running.Remove(Other);

        await _app.TakeOfferCommand.RunAsync();

        _app.Page.ShouldBeSameAs(write);
        write.Text.ShouldBe("half");
        write.Error.ShouldBe($"{Words.AppName("opera.exe")} isn't open any more.");
        write.ShowsError.ShouldBeTrue();
        _app.Offer.ShouldBeNull();
        _vera.Opened.ShouldBe(1);
    }

    [Fact]
    public async Task An_offered_app_closed_meanwhile_leaves_the_steps()
    {
        var steps = await StepsAsync();
        await _app.OpenFromIconAsync(Other);
        _vera.Running.Remove(Other);

        await _app.TakeOfferCommand.RunAsync();

        _app.Page.ShouldBeSameAs(steps);
        steps.Error.ShouldBe($"{Words.AppName("opera.exe")} isn't open any more.");
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task An_app_opened_again_meanwhile_is_the_one_tested()
    {
        var again = FakeVera.Word with { ProcessId = 99 };
        _vera.Running[0] = again;

        await _app.OpenFromIconAsync(FakeVera.Word);

        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(again);
    }

    [Fact]
    public async Task While_an_app_opens_another_press_does_nothing()
    {
        var opened = Hold();
        var first = _app.OpenFromIconAsync(FakeVera.Word);
        _app.IsOpening.ShouldBeTrue();
        _app.CanUsePage.ShouldBeFalse();

        await _app.OpenFromIconAsync(Other);
        await _app.OpenFromIconAsync(null);

        _vera.Opened.ShouldBe(1);
        opened.SetResult();
        await first;
        _app.IsOpening.ShouldBeFalse();
        _app.CanUsePage.ShouldBeTrue();
        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(FakeVera.Word);
    }

    [Fact]
    public async Task While_the_offer_is_taken_nothing_else_can_be_used()
    {
        await WritingAsync("half");
        await _app.OpenFromIconAsync(Other);
        var opened = Hold();
        var taking = _app.TakeOfferCommand.RunAsync();
        _app.Question!.Close(Reply.No);
        await FlowTests.Until(() => _vera.Opened == 2);

        _app.IsOpening.ShouldBeTrue();
        _app.TakeOfferCommand.CanExecute().ShouldBeFalse();
        Menu().ShouldAllBe(c => !c.CanExecute(null));
        await _app.OpenFromIconAsync(FakeVera.Word);
        _app.Offer.ShouldBe(Other);

        opened.SetResult();
        await taking;
        _app.IsOpening.ShouldBeFalse();
        Menu().ShouldAllBe(c => c.CanExecute(null));
        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(Other);
    }

    [Fact]
    public async Task An_app_that_cannot_be_opened_leaves_the_page_usable()
    {
        var write = await WritingAsync("");
        var opened = Hold();
        var opening = _app.OpenFromIconAsync(Other);

        opened.SetException(new InvalidOperationException("Gone."));
        await Should.ThrowAsync<InvalidOperationException>(() => opening);

        _app.IsOpening.ShouldBeFalse();
        _app.CanUsePage.ShouldBeTrue();
        _app.HomeCommand.CanExecute().ShouldBeTrue();
        _app.Page.ShouldBeSameAs(write);
    }

    [Fact]
    public async Task An_open_question_is_answered_first()
    {
        var write = await WritingAsync("");
        var answer = _app.AskAsync("Go ahead?", ct: TestContext.Current.CancellationToken);
        _app.CanUsePage.ShouldBeFalse();

        await _app.OpenFromIconAsync(Other);

        _app.Page.ShouldBeSameAs(write);
        _vera.Opened.ShouldBe(1);
        await _app.Question!.NoCommand.RunAsync();
        await answer;
        _app.CanUsePage.ShouldBeTrue();
    }

    [Fact]
    public async Task A_closed_app_opened_again_is_not_another_app()
    {
        var write = await WritingAsync("half");
        var again = FakeVera.Word with { ProcessId = 99 };
        _vera.Running[0] = again;

        await _app.OpenFromIconAsync(again);

        _app.Page.ShouldBeSameAs(write);
        write.Text.ShouldBe("half");
        _app.Offer.ShouldBeNull();
    }

    [Fact]
    public async Task A_second_app_of_the_same_name_is_offered()
    {
        await WritingAsync("half");
        var second = FakeVera.Word with { ProcessId = 99 };
        _vera.Running.Add(second);

        await _app.OpenFromIconAsync(second);

        _app.Offer.ShouldBe(second);
    }

    [Fact]
    public async Task A_window_gone_while_its_app_runs_is_not_swapped_for_another()
    {
        var gone = FakeVera.Word with { Window = 5 };
        _vera.Running.Insert(0, FakeVera.Word with { ProcessId = 99 });

        await _app.OpenFromIconAsync(gone);

        _app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(gone);
    }

    private TaskCompletionSource Hold()
    {
        var opened = new TaskCompletionSource();
        _vera.Opening = () => opened.Task;
        return opened;
    }

    private ICommand[] Menu() => [_app.HomeCommand, _app.TestCommand, _app.PastCommand, _app.SettingsCommand];

    private async Task<WriteTestViewModel> WritingAsync(string text)
    {
        await _app.OpenFromIconAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = text;
        return write;
    }

    private async Task<StepsViewModel> StepsAsync()
    {
        var write = await WritingAsync("insert a rectangle");
        await write.MakeStepsCommand.RunAsync();
        return (StepsViewModel)_app.Page!;
    }
}
