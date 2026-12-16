using Vera.Application;
using Vera.Desktop.ViewModels;
using Vera.Llm;

namespace Vera.Desktop.Tests;

public sealed class MenuTests : IDisposable
{
    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public MenuTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task What_is_being_written_waits_until_the_tester_comes_back()
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = "half a sentence";

        await _app.PastCommand.RunAsync();
        _app.IsPast.ShouldBeTrue();
        await _app.SettingsCommand.RunAsync();
        _app.IsSettings.ShouldBeTrue();
        await _app.TestCommand.RunAsync();

        _app.Page.ShouldBeSameAs(write);
        await _app.TestCommand.RunAsync(); // Pressing it again throws nothing away either.
        _app.Page.ShouldBeSameAs(write);
    }

    [Fact]
    public async Task After_a_change_in_Settings_the_text_goes_on_with_the_new_model()
    {
        await _app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)_app.Page!).Text = "half a sentence";
        await _app.SettingsCommand.RunAsync();
        var opened = _vera.Opened;

        ((SettingsViewModel)_app.Page!).Look.ComputerVision = true;
        await _app.TestCommand.RunAsync();

        _app.Page.ShouldBeOfType<WriteTestViewModel>().Text.ShouldBe("half a sentence");
        _vera.Opened.ShouldBe(opened + 1);
    }

    [Theory]
    [InlineData(false, typeof(StepsViewModel))]
    [InlineData(true, typeof(WriteTestViewModel))]
    public async Task Steps_stay_after_a_change_unless_only_the_old_model_knows_how_they_go_on(bool looksAgain, Type page)
    {
        _app.Show(new StepsViewModel(_app, _vera.Session, "Insert a rectangle", new TestPlan(FakeSession.Steps("click Insert"), looksAgain, true)));
        await _app.SettingsCommand.RunAsync();
        ((SettingsViewModel)_app.Page!).Look.ComputerVision = true;

        await _app.TestCommand.RunAsync();

        _app.Page.ShouldBeOfType(page);
    }

    [Fact]
    public async Task A_model_that_doesnt_answer_leads_from_Settings_to_the_setup()
    {
        _app.PickApp();
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unreachable, "No answer.");
        await _app.SettingsCommand.RunAsync();

        await _app.TestCommand.RunAsync();

        _app.Page.ShouldBeOfType<SetupViewModel>();
        _app.HasMenu.ShouldBeFalse();
    }

    [Fact]
    public async Task While_VERA_writes_the_steps_the_menu_waits()
    {
        var goOn = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => goOn.Task;
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = "x";

        var making = write.MakeStepsCommand.RunAsync();
        _app.PastCommand.CanExecute().ShouldBeFalse();
        goOn.SetResult(new StepProposal("Which document?", []));
        await making;

        _app.PastCommand.CanExecute().ShouldBeTrue();
    }

    [Fact]
    public async Task A_past_test_belongs_to_the_past_tests()
    {
        _app.RunTest(_vera.Session, "Insert", new TestPlan(FakeSession.Steps("click Insert"), false, true));
        await FlowTests.Until(() => _app.Page is ResultViewModel);
        _app.IsTest.ShouldBeTrue();

        await _app.PastCommand.RunAsync();
        await ((PastTestsViewModel)_app.Page!).Past[0].OpenCommand.RunAsync();

        _app.Page.ShouldBeOfType<ResultViewModel>();
        _app.IsPast.ShouldBeTrue();
        await _app.PastCommand.RunAsync();
        _app.Page.ShouldBeOfType<PastTestsViewModel>();
    }

    [Fact]
    public async Task Classic_or_computer_vision_is_chosen_with_the_app_and_is_the_same_in_Settings()
    {
        _app.PickApp();
        var look = ((PickAppViewModel)_app.Page!).Look;
        look.Classic.ShouldBeTrue();

        look.ComputerVision = true;

        _vera.Settings.PictureOnly.ShouldBeTrue();
        await _app.SettingsCommand.RunAsync();
        var settings = ((SettingsViewModel)_app.Page!).Look;
        settings.ComputerVision.ShouldBeTrue();
        settings.Classic = true;
        await _app.TestCommand.RunAsync();
        ((PickAppViewModel)_app.Page!).Look.Classic.ShouldBeTrue();
    }

    [Fact]
    public async Task Past_tests_are_deleted_only_after_a_yes()
    {
        foreach (var name in new[] { "One", "Two", "Three" })
        {
            _vera.Past.Save(new PastTest(name, "Word", DateTimeOffset.Now, "Passed", [new PastStep("click Insert", "Done", null, null)], true));
        }

        _app.PickApp();
        await _app.PastCommand.RunAsync();
        var page = (PastTestsViewModel)_app.Page!;
        var two = page.Past.Single(p => p.Name == "Two");

        var keeping = two.DeleteCommand.RunAsync();
        _app.Question!.Text.ShouldStartWith("Delete \"Two\"?");
        await _app.Question.NoCommand.RunAsync();
        await keeping;
        page.Past.Count.ShouldBe(3);

        var deleting = two.DeleteCommand.RunAsync();
        await _app.Question!.YesCommand.RunAsync();
        await deleting;
        page.Past.Select(p => p.Name).ShouldBe(["One", "Three"], ignoreOrder: true);

        var all = page.DeleteAllCommand.RunAsync();
        _app.Question!.Text.ShouldStartWith("Delete all 2 past tests?");
        await _app.Question.YesCommand.RunAsync();
        await all;
        page.IsEmpty.ShouldBeTrue();
        _vera.Past.List().ShouldBeEmpty();
    }

    [Fact]
    public async Task From_the_front_page_a_test_that_is_being_written_goes_on()
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = _app.Page;

        await _app.HomeCommand.RunAsync();
        var home = _app.Page.ShouldBeOfType<HomeViewModel>();
        await home.PastCommand.RunAsync();
        _app.IsPast.ShouldBeTrue();
        await _app.HomeCommand.RunAsync();
        await ((HomeViewModel)_app.Page!).StartCommand.RunAsync();

        _app.Page.ShouldBeSameAs(write);
    }
}
