using SkiaSharp;

using Vera.Core;
using Vera.Input;
using Vera.Knowledge;
using Vera.Llm;
using Vera.Replay;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class StepRunnerTests : IDisposable
{
    private static readonly UiElement Window = new(0, "Window", "Shop - cats", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement SearchBox = new(1, "Edit", "Search", new ScreenRect(110, 110, 200, 20), true, "q", "");
    private static readonly UiElement SearchButton = new(2, "Button", "Search", new ScreenRect(320, 110, 60, 20), true, "go");
    private static readonly UiElement Results = new(3, "Hyperlink", "Results for cats", new ScreenRect(110, 150, 200, 20), true, "r");
    private static readonly UiElement Delete = new(4, "Button", "Delete account", new ScreenRect(110, 200, 120, 20), true, "del");

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-steps-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();
    private ITextReader? _reader;

    public StepRunnerTests()
    {
        ScreenShows(Window, SearchBox, SearchButton, Results, Delete);

        // The model finds nothing unless a test says what it points at.
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "There is no such element."));
        ModelPoints("the search box", 1);
        ModelPoints("the search button", 2);
        ModelPoints("the results", 3);
        ModelPoints("the delete button", 4);

        // Like a real store, no secret is saved unless a test saves one (NSubstitute would answer "").
        _secrets.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Steps_that_all_work_pass()
    {
        var result = await RunAsync("type \"cats\" into the search box", "click the search button", "expect the results");

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Select(s => s.Outcome).ShouldBe([StepOutcome.Done, StepOutcome.Done, StepOutcome.Done]);
        result.Steps.Select(s => s.Message).ShouldBe([
            "typed into field \"Search\" (element 1)",
            "clicked button \"Search\" (element 2)",
            "link \"Results for cats\" is shown"]);
    }

    [Fact]
    public async Task The_model_is_asked_to_find_the_element_as_in_Find()
    {
        await RunAsync("click the search button");

        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Description == "Click the search button" && t.ExpectedResult == "The search button has been clicked" && t.Target.ProcessId == 1234),
            Arg.Is<ScreenState>(s => s.Elements.Count == 5),
            Arg.Is<IReadOnlyList<AgentStep>>(h => h.Count == 0),
            Arg.Any<CancellationToken>());
    }

    // The page went on while the model was thinking: the button is lower now, and something else may be where it was.
    [Theory]
    [InlineData("click the search button", "click")]
    [InlineData("double click the search button", "double-click")]
    [InlineData("right click the search button", "right-click")]
    public async Task What_moved_while_the_model_was_thinking_is_acted_on_where_it_is_now(string line, string action)
    {
        var moved = SearchButton with { Id = 3, Bounds = SearchButton.Bounds with { Y = 180 } };
        var advert = Results with { Id = 2, Bounds = SearchButton.Bounds };
        ChangesOnceFound(SearchButton.Bounds, Window, SearchBox, advert, moved);

        var step = (await RunAsync(line)).Steps.ShouldHaveSingleItem();

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        step.Message.ShouldBe($"{action}ed button \"Search\" (element 3)");
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(3), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task A_field_that_moved_is_typed_into_where_it_is_now()
    {
        ChangesOnceFound(SearchBox.Bounds, Window, SearchButton with { Id = 1 }, SearchBox with { Id = 2, Bounds = SearchBox.Bounds with { Y = 180 } });

        (await RunAsync("type \"cats\" into the search box")).Verdict.ShouldBe(Verdict.Passed);

        await _adapter.Received(1).TypeAsync(ActionTarget.Element(2), "cats", Arg.Any<CancellationToken>());
    }

    // Either end of a drag.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_is_dragged_and_where_it_is_dropped_are_both_looked_at_again(bool source)
    {
        ChangesOnceFound((source ? Results : SearchBox).Bounds, Window, Results with { Id = 1, Bounds = Results.Bounds with { Y = 200 } }, SearchBox with { Id = 2, Bounds = SearchBox.Bounds with { Y = 260 } });

        (await RunAsync("drag the results to the search box")).Verdict.ShouldBe(Verdict.Passed);

        await _adapter.Received(1).DragAsync(ActionTarget.Element(1), ActionTarget.Element(2), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_went_away_while_the_model_was_thinking_isnt_clicked(bool another)
    {
        // "Cancel" is where "Search" was.
        ChangesOnceFound(SearchButton.Bounds, another ? [Window, SearchBox, SearchButton with { Name = "Cancel", Locator = "cancel" }] : [Window, SearchBox]);

        var step = (await RunAsync("click the search button")).Steps.ShouldHaveSingleItem();

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("button \"Search\" went away while VERA was looking, so VERA did nothing.");
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // The box on the picture is still there, but it is something else now.
    [Fact]
    public async Task What_turned_risky_while_the_model_was_thinking_is_asked_about()
    {
        var window = new DrawnBoxWindow(Window.Bounds);
        window.Draws("the icon", DrawnBoxWindow.Box("Button", "Open", new ScreenRect(300, 120, 20, 20)));
        window.Adapter.HasChangedAsync(Arg.Any<ScreenRect>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            window.Draws("the icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
            return true;
        });
        var asked = new List<string>();

        var result = await new StepRunner(_ => window.Adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop", Steps("click the icon"), what =>
            {
                asked.Add(what);
                return Task.FromResult(false);
            }, null, null, Ct);

        asked.ShouldBe(["click button \"Delete\""]);
        result.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        await window.Adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // It is somewhere else for a moment while the page is drawn again.
    [Fact]
    public async Task What_comes_back_is_clicked()
    {
        var readings = 0;
        _adapter.HasChangedAsync(SearchButton.Bounds, Arg.Any<CancellationToken>()).Returns(true);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => ++readings == 2 ? Screen("Shop", Window, SearchBox) : Screen("Shop", Window, SearchBox, SearchButton));

        (await RunWaitingAsync("click the search button")).Verdict.ShouldBe(Verdict.Passed);

        readings.ShouldBe(3);
    }

    // A video or a spinner on it never stays the same.
    [Fact]
    public async Task What_keeps_changing_is_looked_at_only_once_more()
    {
        _adapter.HasChangedAsync(Arg.Any<ScreenRect>(), Arg.Any<CancellationToken>()).Returns(true);

        (await RunAsync("click the search button")).Verdict.ShouldBe(Verdict.Passed);

        await _adapter.Received(1).HasChangedAsync(Arg.Any<ScreenRect>(), Arg.Any<CancellationToken>());
        await _adapter.Received(2).GetScreenStateAsync(Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // This place looks other than in the first reading, and the window shows these elements now.
    private void ChangesOnceFound(ScreenRect place, params UiElement[] now)
    {
        var readings = 0;
        _adapter.HasChangedAsync(place, Arg.Any<CancellationToken>()).Returns(true);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => Screen("Shop", ++readings == 1 ? [Window, SearchBox, SearchButton, Results, Delete] : now));
    }

    [Fact]
    public async Task The_command_decides_the_action_not_the_model()
    {
        // The model answers "type" for the button, but the step says click.
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == "Click the search button"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Type, ActionTarget.Element(2), "something", "It's the button"));

        await RunAsync("click the search button");

        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task Pressing_keys_and_checking_the_title_need_no_model()
    {
        await RunAsync("press enter", "expect title contains \"cats\"");

        await _llm.DidNotReceiveWithAnyArgs().DecideNextActionAsync(default!, default!, default!, Ct);
    }

    [Fact]
    public async Task The_picked_window_is_passed_to_the_adapter()
    {
        await NewRunner().RunAsync(1234, "Shop", Steps("press enter"), null, null, null, Ct, window: 77);

        await _adapter.Received(1).StartAsync(Arg.Is<AppTarget>(t => t.Window == 77 && t.Name == "Shop"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_window_is_read_before_each_step()
    {
        await RunAsync("type \"cats\" into the search box", "click the search button", "press enter");

        Received.InOrder(() =>
        {
            _adapter.StartAsync(Arg.Is<AppTarget>(t => t.ProcessId == 1234), Arg.Any<CancellationToken>());
            _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>());
            _adapter.TypeAsync(ActionTarget.Element(1), "cats", Arg.Any<CancellationToken>());
            _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>());
            _adapter.ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
            _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>());
            _adapter.PressKeyAsync("enter", Arg.Any<CancellationToken>());
        });
    }

    [Theory]
    [InlineData("scroll down 3 in the results", 3, 0)]
    [InlineData("scroll up 2 in the results", -2, 0)]
    [InlineData("scroll right 4 in the results", 0, 4)]
    [InlineData("scroll left 1 in the results", 0, -1)]
    public async Task A_scroll_step_scrolls_in_the_element_the_model_found(string line, int down, int right)
    {
        var result = await RunAsync(line);

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).ScrollAsync(ActionTarget.Element(3), down, right, Arg.Any<CancellationToken>());
        result.Steps[0].Message.ShouldStartWith("scrolled ");
        result.Steps[0].Message.ShouldEndWith("in link \"Results for cats\" (element 3)");
    }

    [Theory]
    [InlineData("scroll down 6 in the page")]
    [InlineData("scroll down 6 in the window")]
    [InlineData("scroll down 6 in the browser window")]
    public async Task Scrolling_the_whole_page_needs_no_element(string line)
    {
        ScreenShows(Window);

        var result = await RunAsync(line);

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).ScrollAsync(ActionTarget.Element(0), 6, 0, Arg.Any<CancellationToken>());
        result.Steps[0].Message.ShouldBe("scrolled down 6 in the window");
    }

    [Theory]
    [InlineData("click the page")]
    [InlineData("hover over the window")]
    public async Task Only_a_scroll_takes_the_whole_window(string line)
    {
        ScreenShows(Window);

        (await RunAsync(line)).Verdict.ShouldBe(Verdict.Inconclusive);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(700, 10)]
    [InlineData(1500, 40)]
    [InlineData(350, 100)]
    [InlineData(350, 120)]
    [InlineData(480, 200)]
    [InlineData(900, 100)]
    public async Task Scroll_until_stops_when_the_element_shows(int catAt, int pixelsPerNotch)
    {
        var page = new Page(pageHeight: 2400, pixelsPerNotch, catAt, _adapter, _llm);

        var result = await RunAsync("scroll down until the orange cat", "hover over the orange cat");

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        result.Steps[0].Message.ShouldStartWith("found link \"Orange cat\" ");
        page.Scrolls.ShouldBeLessThanOrEqualTo(StepRunner.MaxScrolls);
        await _adapter.ReceivedWithAnyArgs(1).HoverAsync(default!, Ct);
    }

    [Fact]
    public async Task Scroll_until_moves_less_than_a_window_at_a_time_once_it_knows_the_distance()
    {
        var page = new Page(pageHeight: 2400, pixelsPerNotch: 10, catAt: 1500, _adapter, _llm);

        await RunAsync("scroll down until the orange cat");

        page.Notches[0].ShouldBe(StepRunner.FirstNotches);
        page.Notches.Take(4).ShouldBe([3, 6, 12, 18]);
        page.Notches.Skip(4).ShouldAllBe(n => n == 18);
    }

    [Fact]
    public async Task Scroll_until_first_waits_for_a_page_that_is_still_opening()
    {
        ScreensShow(Screen("Old", Window, Delete), Screen("Shop", Window, SearchBox), Screen("Shop", Window, SearchBox, SearchButton, Results));

        var result = await RunWaitingAsync("scroll down until the results");

        result.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(1);
        await _adapter.DidNotReceiveWithAnyArgs().ScrollAsync(default!, default, default, Ct);
    }

    [Theory]
    [InlineData(AgentActionType.Done)]
    [InlineData(AgentActionType.Wait)]
    public async Task A_field_that_already_has_the_focus_is_found_when_the_model_first_says_done(AgentActionType first)
    {
        ModelAnswers("the search box", new AgentAction(first, null, null, "It is already focused"));
        ModelPoints("the search box, even if it is already selected or focused", 1);

        var result = await RunAsync("type \"cats\" into the search box");

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "cats", Arg.Any<CancellationToken>());
        await ModelWasAsked(2);
    }

    [Theory]
    [InlineData("expect the results", true)]
    [InlineData("scroll down until the results", true)]
    [InlineData("click the results", false)]
    public async Task A_check_or_a_search_must_match_and_not_be_the_closest_thing(string line, bool mustMatch)
    {
        await RunAsync(line);

        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.ExpectedResult.Contains("don't pick the closest thing", StringComparison.Ordinal) == mustMatch),
            Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Expect_no_fails_when_it_is_still_there()
    {
        var result = await RunAsync("expect no results");

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Steps[0].Message.ShouldBe("link \"Results for cats\" is still shown.");
    }

    [Fact]
    public async Task Expect_no_passes_when_the_model_sees_none()
    {
        var result = await RunAsync("expect no moon");

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps[0].Message.ShouldBe("VERA sees no moon on this screen");
        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.ExpectedResult.Contains("Answer fail only if", StringComparison.Ordinal)),
            Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Expect_no_waits_for_it_to_go()
    {
        ScreensShow(Screen("Shop", Window, Results), Screen("Shop", Window, Results), Screen("Shop", Window, SearchBox));
        ModelPointsWhenShown("the results", Results);

        (await RunWaitingAsync("expect no results")).Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(2);
    }

    [Fact]
    public async Task Expect_no_does_not_pass_when_nothing_can_be_read()
    {
        ScreenShows(Window);

        (await RunAsync("expect no results")).Verdict.ShouldBe(Verdict.Inconclusive);
    }

    [Fact]
    public async Task A_check_that_something_is_deleted_never_passes_on_the_thing_itself()
    {
        ModelPoints("the results to be deleted", 3);

        var result = await RunAsync("expect the results to be deleted");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldContain("expect no");
    }

    [Fact]
    public async Task An_element_that_is_not_there_is_asked_about_once()
    {
        await RunAsync("click the moon");

        await ModelWasAsked(1);
    }

    [Fact]
    public async Task Scroll_until_stops_at_the_end_of_the_page()
    {
        var page = new Page(pageHeight: 700, pixelsPerNotch: 50, catAt: null, _adapter, _llm);

        var result = await RunAsync("scroll down until the orange cat", "press enter");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("I scrolled down to the end and can't find \"the orange cat\". The model's last answer: No cat");
        page.Scrolls.ShouldBeLessThan(StepRunner.MaxScrolls);
    }

    [Fact]
    public async Task Scroll_until_gives_up_on_a_page_without_end()
    {
        var page = new Page(pageHeight: 1_000_000, pixelsPerNotch: 10, catAt: null, _adapter, _llm);

        var result = await RunAsync("scroll down until the orange cat");

        result.Steps[0].Message.ShouldBe("I scrolled down 10 times and can't find \"the orange cat\". The model's last answer: No cat");
        page.Scrolls.ShouldBe(StepRunner.MaxScrolls);
        await ModelWasAsked(StepRunner.MaxScrolls + 1);
    }

    [Fact]
    public async Task Scroll_until_says_when_the_window_does_not_scroll_and_asks_the_model_once()
    {
        var result = await RunAsync("scroll up until the orange cat");

        result.Steps[0].Message.ShouldBe("I can't find \"the orange cat\", and the window doesn't scroll up. The model's last answer: There is no such element.");
        await _adapter.Received(1).ScrollAsync(ActionTarget.Element(0), -StepRunner.FirstNotches, 0, Arg.Any<CancellationToken>());
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task A_drag_step_drags_one_found_element_onto_the_other()
    {
        var result = await RunAsync("drag the results to the search box");

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).DragAsync(ActionTarget.Element(3), ActionTarget.Element(1), Arg.Any<CancellationToken>());
        result.Steps[0].Message.ShouldBe("dragged link \"Results for cats\" (element 3) to field \"Search\" (element 1)");
    }

    [Fact]
    public async Task A_drag_onto_the_element_itself_is_not_done()
    {
        ModelPoints("the results link", 3);

        var result = await RunAsync("drag the results to the results link");

        result.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        await _adapter.DidNotReceiveWithAnyArgs().DragAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_drop_onto_a_risky_element_is_asked_first_like_a_click()
    {
        string? asked = null;

        var result = await RunAsync(["drag the results to the delete button"], e =>
        {
            asked = e;
            return Task.FromResult(false);
        });

        asked.ShouldBe("drop onto button \"Delete account\"");
        result.Steps[0].Message.ShouldBe("Stopped: dropping onto button \"Delete account\" wasn't approved.");
        await _adapter.DidNotReceiveWithAnyArgs().DragAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task An_approved_drop_onto_a_disabled_risky_element_is_done()
    {
        // A drop area such as a trash can is often shown as disabled; it still takes drops.
        ScreenShows(Window, SearchBox, SearchButton, Results, Delete with { IsEnabled = false });

        var result = await RunAsync(["drag the results to the delete button"], _ => Task.FromResult(true));

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[0].Message);
        await _adapter.Received(1).DragAsync(ActionTarget.Element(3), ActionTarget.Element(4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_dragged_element_that_turned_disabled_after_the_question_is_not_dragged()
    {
        var result = await RunAsync(["drag the results to the delete button"], _ =>
        {
            ScreenShows(Window, SearchBox, SearchButton, Results with { IsEnabled = false }, Delete);
            return Task.FromResult(true);
        });

        result.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        await _adapter.DidNotReceiveWithAnyArgs().DragAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_hover_step_rests_on_the_element_the_model_found()
    {
        var result = await RunAsync("hover over the search button");

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).HoverAsync(ActionTarget.Element(2), Arg.Any<CancellationToken>());
        result.Steps[0].Message.ShouldBe("hovered over button \"Search\" (element 2)");
    }

    [Fact]
    public async Task Right_and_double_click_steps_use_their_own_click()
    {
        var result = await RunAsync("right click the search button", "double click the search button");

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Right, Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.DoubleClick, Arg.Any<CancellationToken>());
        await _adapter.DidNotReceive().ClickAsync(Arg.Any<ActionTarget>(), ClickKind.Left, Arg.Any<CancellationToken>());
        result.Steps.Select(s => s.Message).ShouldBe(["right-clicked button \"Search\" (element 2)", "double-clicked button \"Search\" (element 2)"]);
    }

    [Fact]
    public async Task A_risky_double_click_is_asked_first_but_a_right_click_only_opens_a_menu()
    {
        var asked = new List<string>();

        var result = await RunAsync(["right click the delete button", "double click the delete button"], what => { asked.Add(what); return Task.FromResult(false); });

        asked.ShouldBe(["double click button \"Delete account\""]);
        result.Verdict.ShouldBe(Verdict.Inconclusive);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(4), ClickKind.Right, Arg.Any<CancellationToken>());
        await _adapter.DidNotReceive().ClickAsync(Arg.Any<ActionTarget>(), Arg.Is<ClickKind>(k => k != ClickKind.Right), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task After_asking_a_menu_opened_by_a_right_click_is_opened_again_the_same_way()
    {
        var menuOpen = false;
        MenuOpens(() => menuOpen, open => menuOpen = open);
        _adapter.ClickAsync(ActionTarget.Element(5), ClickKind.Right, Arg.Any<CancellationToken>()).Returns(_ => { menuOpen = true; return Task.CompletedTask; });

        var result = await RunAsync(["right click the more button", "click delete note"], _ => { menuOpen = false; return Task.FromResult(true); });

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        await _adapter.Received(2).ClickAsync(ActionTarget.Element(5), ClickKind.Right, Arg.Any<CancellationToken>());
        await _adapter.DidNotReceive().ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(6), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_secret_is_typed_but_never_shown()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");

        var result = await RunAsync("type \"{{secret:pw}}\" into the search box");

        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "s3cret", Arg.Any<CancellationToken>());
        result.Steps[0].Step.ToString().ShouldBe("type \"{{secret:pw}}\" into the search box");
        result.Steps[0].Message.ShouldNotContain("s3cret");
    }

    [Fact]
    public async Task A_typed_secret_shown_by_the_app_never_reaches_the_model_or_the_messages()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        ScreensShow(
            Screen("Shop", Window, SearchBox, Results),
            Screen("Shop", Window, SearchBox with { Value = "s3cret" }, Results with { Name = "Welcome s3cret" }));

        var result = await RunAsync("type \"{{secret:pw}}\" into the search box", "click the results", "expect the search box contains \"cats\"");

        result.Steps[^1].Message.ShouldBe("field \"Search\" has \"***\", which doesn't contain \"cats\".");
        result.Steps.ShouldAllBe(s => !s.Message.Contains("s3cret"));
        var seen = _llm.ReceivedCalls().SelectMany(c => c.GetArguments().OfType<ScreenState>()).ToList();
        seen.Count.ShouldBeGreaterThan(1);
        seen.SelectMany(s => s.Elements).ShouldAllBe(e => !e.Name.Contains("s3cret") && (e.Value == null || !e.Value.Contains("s3cret")));
    }

    [Fact]
    public async Task A_typed_secret_stays_hidden_in_later_runs_and_is_read_from_the_store_once()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        var trail = new SecretTrail();
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, trail: trail);
        await runner.RunAsync(1234, "Shop", Steps("type \"{{secret:pw}}\" into the search box"), null, null, null, Ct);
        ScreenShows(Window, SearchBox with { Value = "s3cret" }, SearchButton, Results, Delete);

        // Another runner, e.g. for another model, shares the trail.
        var later = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, trail: trail);
        var result = await later.RunAsync(1234, "Shop", Steps("expect the search box contains \"cats\""), null, null, null, Ct);

        result.Steps[0].Message.ShouldBe("field \"Search\" has \"***\", which doesn't contain \"cats\".");
        await _secrets.Received(1).GetAsync("pw", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_model_API_key_is_never_typed_into_the_app()
    {
        _secrets.GetAsync("gemini", Arg.Any<CancellationToken>()).Returns("AIza-key");
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, apiKeyNames: ["Gemini"]);

        var result = await runner.RunAsync(1234, "Shop", Steps("type \"{{secret:gemini}}\" into the search box"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("\"gemini\" is VERA's model API key, not a test secret. Save the app's own secret in Settings under another name.");
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
        await _secrets.DidNotReceiveWithAnyArgs().GetAsync(default!, Ct);
    }

    [Fact]
    public async Task A_model_API_key_is_never_typed_under_another_spelling()
    {
        // The secret store reads gemini-key and gemini_key as the same secret.
        _secrets.GetAsync("gemini_key", Arg.Any<CancellationToken>()).Returns("AIza-key");
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, apiKeyNames: ["gemini-key"]);

        var result = await runner.RunAsync(1234, "Shop", Steps("type \"{{secret:gemini_key}}\" into the search box"), null, null, null, Ct);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[0].Message.ShouldBe("\"gemini_key\" is VERA's model API key, not a test secret. Save the app's own secret in Settings under another name.");
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_secret_with_a_similar_but_different_name_is_typed()
    {
        _secrets.GetAsync("gemini2", Arg.Any<CancellationToken>()).Returns("app-pw");
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, apiKeyNames: ["gemini"]);

        var result = await runner.RunAsync(1234, "Shop", Steps("type \"{{secret:gemini2}}\" into the search box"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[0].Message);
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "app-pw", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_secret_that_is_not_saved_stops_the_run_before_typing()
    {
        var result = await RunAsync("type \"{{secret:pw}}\" into the search box", "click the search button");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.Count.ShouldBe(1);
        result.Steps[0].Message.ShouldBe("Secret \"pw\" isn't saved. Save it in Settings.");
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task An_element_the_model_cannot_find_is_inconclusive_and_stops_the_run()
    {
        var result = await RunAsync("click the log in button", "click the search button");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.Count.ShouldBe(1);
        result.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[0].Message.ShouldBe("I can't find \"the log in button\" on this screen. There is no such element.");
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task An_unreadable_model_answer_is_inconclusive()
    {
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AgentAction>(new UnreadableAnswerException()));

        var result = await RunAsync("click the search button");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
    }

    // Private text is ticked and the text can't be read: the picture isn't sent, so the step isn't done and says why (#31).
    [Fact]
    public async Task A_picture_that_cant_be_read_ends_the_step_with_the_privacy_message()
    {
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AgentAction>(new PrivacyCheckUnavailableException("no OCR language")));

        var result = await RunAsync("click the search button", "press tab");

        result.Verdict.ShouldNotBe(Verdict.Passed);
        var step = result.Steps.ShouldHaveSingleItem();
        step.Message.ShouldNotBeNull().ShouldContain("was not sent");
        await _adapter.DidNotReceive().PressKeyAsync("tab", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_model_that_cannot_be_reached_stops_the_run_and_keeps_the_steps_done()
    {
        var unreachable = new HttpRequestException("Connection refused");
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == "Click the search button"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AgentAction>(unreachable));

        var result = await RunAsync("press enter", "click the search button", "press tab");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.StoppedBy.ShouldBeSameAs(unreachable);
        result.Steps.Select(s => s.Step.ToString()).ShouldBe(["press enter"]);
        await _adapter.DidNotReceive().PressKeyAsync("tab", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_run_that_is_not_stopped_has_no_error()
    {
        (await RunAsync("press enter")).StoppedBy.ShouldBeNull();
    }

    [Fact]
    public async Task A_stop_by_the_tester_ends_the_run_and_keeps_the_steps_done()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        // The tester stops while the model looks for the button.
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == "Click the search button"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                stop.Cancel();
                return Task.FromCanceled<AgentAction>(stop.Token);
            });

        var result = await NewRunner().RunAsync(1234, "Shop", Steps("press enter", "click the search button", "press tab"), null, null, null, stop.Token);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.StoppedByTester.ShouldBeTrue();
        result.StoppedBy.ShouldBeNull();
        result.Steps.Select(s => s.Step.ToString()).ShouldBe(["press enter"]);
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        await _adapter.DidNotReceive().PressKeyAsync("tab", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_stop_that_a_step_turns_into_its_own_failure_is_still_the_testers_stop()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        _adapter.PressKeyAsync("enter", Arg.Any<CancellationToken>()).Returns(_ =>
        {
            stop.Cancel();
            return Task.FromException(new InvalidOperationException("The window moved since VERA last looked at it. Read it again."));
        });

        var result = await NewRunner().RunAsync(1234, "Shop", Steps("press enter"), null, null, null, stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Steps.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_stop_before_the_run_starts_runs_no_step()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await stop.CancelAsync();
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(Task.FromCanceled(stop.Token));

        var result = await NewRunner().RunAsync(1234, "Shop", Steps("press enter"), null, null, null, stop.Token);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.StoppedByTester.ShouldBeTrue();
        result.Steps.ShouldBeEmpty();
        await _adapter.DidNotReceiveWithAnyArgs().PressKeyAsync(default!, Ct);
    }

    [Fact]
    public async Task A_run_that_is_not_stopped_is_not_stopped_by_the_tester()
    {
        (await RunAsync("press enter")).StoppedByTester.ShouldBeFalse();
    }

    [Fact]
    public async Task A_disabled_element_is_not_clicked()
    {
        ScreenShows(Window, SearchButton with { IsEnabled = false });

        var result = await RunAsync("click the search button");

        result.Steps[0].Message.ShouldBe("button \"Search\" is disabled.");
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Typing_into_something_that_cannot_take_text_is_not_done()
    {
        ModelPoints("the notepad", 2);

        var result = await RunAsync("type \"cats\" into notepad");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("button \"Search\" can't take text. Describe the field or text area to type into.");
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_text_area_can_be_typed_into()
    {
        var page = new UiElement(5, "Document", "Text editor", new ScreenRect(110, 240, 380, 150), true, "page");
        ScreenShows(Window, page);
        ModelPoints("the notepad", 5);

        var result = await RunAsync("type \"cats\" into notepad");

        result.Steps[0].Message.ShouldBe("typed into text area \"Text editor\" (element 5)");
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(5), "cats", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_expect_the_model_cannot_find_fails_the_run()
    {
        var result = await RunAsync("expect the results for dogs");

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Steps[0].Outcome.ShouldBe(StepOutcome.CheckFailed);
        result.Steps[0].Message.ShouldBe("I can't find \"the results for dogs\" on this screen. There is no such element.");
    }

    [Fact]
    public async Task An_expect_in_a_window_without_elements_is_inconclusive_not_failed()
    {
        ScreenShows(Window);

        var result = await RunAsync("expect the results list");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[0].Message.ShouldBe("VERA can't see any buttons or fields in this window. Is it minimized?");
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task An_expect_waits_for_a_slow_app()
    {
        ModelPoints("the results list", 3);
        ScreensShow(Screen("Shop", Window, SearchBox), Screen("Shop", Window), Screen("Shop", Window, SearchBox, Results));

        var result = await RunWaitingAsync("expect the results list");

        result.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(2);
    }

    [Fact]
    public async Task The_model_is_asked_again_only_when_the_window_changed()
    {
        ScreenShows(Window, SearchBox);

        var result = await RunWaitingAsync("expect the results for dogs");

        result.Verdict.ShouldBe(Verdict.Failed);
        await ModelWasAsked(1);
        // Read again at least once; how often depends on the machine's speed (a slow CI runner manages only a few reads in 0.5 s).
        _adapter.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IAppAdapter.GetScreenStateAsync)).ShouldBeGreaterThan(1);
    }

    [Fact]
    public async Task Expect_contains_waits_for_the_text_without_asking_the_model_again()
    {
        ScreensShow(Screen("Shop", Window, SearchBox with { Value = "" }), Screen("Shop", Window, SearchBox with { Value = "cats" }));

        var result = await RunWaitingAsync("expect the search box contains \"cats\"");

        result.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task Expect_title_waits_for_the_title()
    {
        ScreensShow(Screen("Shop", Window), Screen("Shop - cats", Window));

        (await RunWaitingAsync("expect title contains \"cats\"")).Verdict.ShouldBe(Verdict.Passed);
    }

    [Fact]
    public async Task A_click_waits_for_a_button_to_be_enabled()
    {
        ScreensShow(Screen("Shop", Window, SearchButton with { IsEnabled = false }), Screen("Shop", Window, SearchButton));

        var result = await RunWaitingAsync("click the search button");

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task Expect_contains_checks_the_text_in_code()
    {
        ScreenShows(Window, SearchBox with { Value = "cats\r" });

        (await RunAsync("expect the search box contains \"CATS\"")).Verdict.ShouldBe(Verdict.Passed);
        var failed = await RunAsync("expect the search box contains \"dogs\"");

        failed.Verdict.ShouldBe(Verdict.Failed);
        failed.Steps[0].Message.ShouldBe("field \"Search\" has \"cats\", which doesn't contain \"dogs\".");
    }

    [Fact]
    public async Task A_field_whose_text_cannot_be_read_is_inconclusive()
    {
        ScreenShows(Window, SearchBox with { Value = null });

        var result = await RunAsync("expect the search box contains \"cats\"");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("VERA can't read the text of field \"Search\".");
    }

    [Fact]
    public async Task Expect_title_checks_the_window_title()
    {
        (await RunAsync("expect title contains \"cats\"")).Verdict.ShouldBe(Verdict.Passed);
        var failed = await RunAsync("expect title contains \"dogs\"");

        failed.Steps[0].Message.ShouldBe("The title is \"Shop - cats\", which doesn't contain \"dogs\".");
    }

    [Fact]
    public async Task A_risky_click_is_asked_first_and_a_no_stops_the_run()
    {
        string? asked = null;

        var result = await RunAsync(["click the delete button"], e => { asked = e; return Task.FromResult(false); });

        asked.ShouldBe("click button \"Delete account\"");
        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("Stopped: clicking button \"Delete account\" wasn't approved.");
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Theory]
    [InlineData("press delete", true)]
    [InlineData("press the delete key", true)]
    [InlineData("press cmd+backspace", true)]
    [InlineData("press shift+delete", true)]
    [InlineData("press alt+f4", true)]
    [InlineData("press ctrl+w", true)]
    [InlineData("press backspace", false)]
    [InlineData("press enter", false)]
    public async Task A_key_that_deletes_is_asked_first(string line, bool asks)
    {
        var asked = new List<string>();

        var result = await RunAsync([line], what => { asked.Add(what); return Task.FromResult(false); });

        asked.Count.ShouldBe(asks ? 1 : 0);
        result.Verdict.ShouldBe(asks ? Verdict.Inconclusive : Verdict.Passed);
        await _adapter.Received(asks ? 0 : 1).PressKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task After_asking_a_closed_menu_is_opened_again_and_only_then_clicked()
    {
        var menuOpen = false;
        MenuOpens(() => menuOpen, open => menuOpen = open);

        var result = await RunAsync(["click the more button", "click delete note"], _ => { menuOpen = false; return Task.FromResult(true); });

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        await _adapter.Received(2).ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(6), ClickKind.Left, Arg.Any<CancellationToken>());
        await ModelWasAsked(2);
    }

    [Fact]
    public async Task A_menu_that_stayed_open_is_not_opened_twice()
    {
        var menuOpen = false;
        MenuOpens(() => menuOpen, open => menuOpen = open);

        var result = await RunAsync(["click the more button", "expect delete note", "click delete note"], _ => Task.FromResult(true));

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(6), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_menu_that_does_not_open_again_stops_without_a_click()
    {
        var menuOpen = false;
        MenuOpens(() => menuOpen, open => menuOpen = open);

        var result = await RunAsync(["click the more button", "press tab", "click delete note"], _ => { menuOpen = false; return Task.FromResult(true); });

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[^1].Message.ShouldBe("menu \"Delete Note\" isn't there any more after the question, so VERA did nothing.");
        await _adapter.DidNotReceive().ClickAsync(ActionTarget.Element(6), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Something_else_that_is_gone_after_the_question_is_not_brought_back_by_repeating_a_step()
    {
        var asked = false;
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => asked ? Screen("Shop", Window, SearchButton) : Screen("Shop", Window, SearchButton, Delete));

        var result = await RunAsync(["click the search button", "click the delete button"], _ => { asked = true; return Task.FromResult(true); });

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
        await _adapter.DidNotReceive().ClickAsync(ActionTarget.Element(4), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_element_that_moved_while_asking_is_clicked_by_its_new_number()
    {
        var asked = false;
        var moved = Delete with { Id = 1, Bounds = new ScreenRect(300, 300, 120, 20) };
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => asked ? Screen("Shop", Window, moved) : Screen("Shop", Window, SearchButton, Delete));

        await RunAsync(["click the delete button"], _ => { asked = true; return Task.FromResult(true); });

        await _adapter.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task VERAs_window_comes_back_before_the_question()
    {
        var window = new FrontWindow(77);
        var front = Substitute.For<IFrontWindow>();
        front.Current().Returns(window);
        var order = new List<string>();
        front.BringBackAsync(window, Arg.Any<CancellationToken>()).Returns(_ => { order.Add("front"); return true; });
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, front);

        await runner.RunAsync(1234, "Shop", Steps("click the search button", "click the delete button"), _ => { order.Add("asked"); return Task.FromResult(true); }, null, null, Ct);

        order.ShouldBe(["front", "asked", "front"]);
    }

    // #58: without this the tester had to click back into VERA after every run.
    [Fact]
    public async Task VERAs_window_comes_back_when_the_run_ends_even_after_a_stop()
    {
        var window = new FrontWindow(77);
        var front = Substitute.For<IFrontWindow>();
        front.Current().Returns(window);
        using var stop = new CancellationTokenSource();
        _adapter.ClickAsync(Arg.Any<ActionTarget>(), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>()).Returns(_ => { stop.Cancel(); return Task.CompletedTask; });
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, front);

        var result = await runner.RunAsync(1234, "Shop", Steps("click the search button", "press enter"), null, null, null, stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        await front.Received(1).BringBackAsync(window, CancellationToken.None);
    }

    // #105: between two batches of steps a menu the first batch opened must stay open, so VERA's window doesn't take the front.
    [Fact]
    public async Task The_app_stays_in_front_after_a_batch_that_went_through()
    {
        var front = FrontWithAppInFront();
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, front);

        var result = await runner.RunAsync(1234, "Shop", Steps("click the search button"), null, null, null, Ct, askIn: new FrontWindow(77), leaveAppInFrontIfDone: true);

        result.Verdict.ShouldBe(Verdict.Passed);
        await front.DidNotReceive().BringBackAsync(Arg.Any<FrontWindow>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task VERAs_window_comes_back_after_a_batch_that_failed()
    {
        var front = FrontWithAppInFront();
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, front);

        var result = await runner.RunAsync(1234, "Shop", Steps("click the missing button"), null, null, null, Ct, askIn: new FrontWindow(77), leaveAppInFrontIfDone: true);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        await front.Received(1).BringBackAsync(new FrontWindow(77), CancellationToken.None);
    }

    // A later batch starts with the app in front, but the question still belongs in VERA's window.
    [Fact]
    public async Task A_risky_question_comes_up_in_the_window_given()
    {
        var front = FrontWithAppInFront();
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, front);

        await runner.RunAsync(1234, "Shop", Steps("click the delete button"), _ => Task.FromResult(true), null, null, Ct, askIn: new FrontWindow(77));

        await front.Received().BringBackAsync(new FrontWindow(77), Arg.Any<CancellationToken>());
        await front.DidNotReceive().BringBackAsync(new FrontWindow(88), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_chat_can_note_VERAs_window_and_bring_it_back_after_the_batches()
    {
        var front = FrontWithAppInFront();
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, front);

        var noted = runner.FrontNow();
        await runner.BringBackAsync(noted);

        noted.ShouldBe(new FrontWindow(88));
        await front.Received(1).BringBackAsync(new FrontWindow(88), CancellationToken.None);
    }

    // The app's window (88) is in front, as after a batch that left it there.
    private static IFrontWindow FrontWithAppInFront()
    {
        var front = Substitute.For<IFrontWindow>();
        front.Current().Returns(new FrontWindow(88));
        front.BringBackAsync(Arg.Any<FrontWindow>(), Arg.Any<CancellationToken>()).Returns(true);
        return front;
    }

    [Fact]
    public async Task A_never_do_click_in_steps_the_AI_proposed_is_not_done_even_when_approved()
    {
        var result = await NewRunner().RunAsync(1234, "Shop", Steps("click the delete button"), _ => Task.FromResult(true), null, null, Ct, proposedByVera: true);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe(
            "Stopped: VERA doesn't act on button \"Delete account\" (\"delete account\") in steps the AI proposed. Write the step yourself to run it.");
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task A_never_do_click_in_steps_the_AI_proposed_is_refused_without_approval_too()
    {
        var result = await NewRunner().RunAsync(1234, "Shop", Steps("click the delete button"), null, null, null, Ct, proposedByVera: true);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task A_risky_click_that_is_approved_is_done()
    {
        var result = await RunAsync(["click the delete button"], _ => Task.FromResult(true));

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(4), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Safe_clicks_and_runs_without_approval_ask_nothing()
    {
        var asks = 0;

        await RunAsync(["click the search button"], _ => { asks++; return Task.FromResult(true); });
        await RunAsync("click the delete button");

        asks.ShouldBe(0);
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(4), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_error_from_the_app_is_the_steps_message()
    {
        _adapter.ClickAsync(Arg.Any<ActionTarget>(), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("The window moved since VERA last looked at it. Read it again.")));

        var result = await RunAsync("click the search button");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("The window moved since VERA last looked at it. Read it again.");
    }

    [Theory]
    [InlineData("expect the results")]
    [InlineData("expect no results")]
    [InlineData("click the results")]
    [InlineData("scroll down until the results")]
    public async Task When_the_model_gives_up_the_step_is_inconclusive_not_failed_or_passed(string line)
    {
        ModelAnswers("the results", new AgentAction(AgentActionType.GiveUp, null, null, "The page never finished loading"));

        var result = await RunAsync(line);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("The AI gave up: The page never finished loading");
    }

    // The model saw the thing but pointed at a spot, not a numbered element: that is neither "there" nor "gone".
    [Theory]
    [InlineData("expect the results")]
    [InlineData("expect no results")]
    [InlineData("click the results")]
    public async Task When_the_model_points_at_a_spot_the_step_is_inconclusive(string line)
    {
        ModelAnswers("the results", new AgentAction(AgentActionType.Click, ActionTarget.At(new ScreenPoint(40, 40)), null, "Under the heading"));

        var result = await RunAsync(line);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldStartWith("The AI pointed at a spot, not at one of the numbered elements");
        await _adapter.DidNotReceive().ClickAsync(Arg.Any<ActionTarget>(), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    // Plain text isn't in the system's list; with text reading it is, after the elements (#60).
    [Fact]
    public async Task Plain_text_on_the_screen_can_be_expected()
    {
        ScreenHasText("Item added to cart.");
        ModelPointsWhenShown("the cart message", TextLine("Item added to cart."));

        var result = await RunAsync("expect the cart message");

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps[0].Message.ShouldBe("text \"Item added to cart.\" is shown");
    }

    [Fact]
    public async Task Text_that_went_away_is_gone()
    {
        var shown = true;
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => shown ? [new ScreenText("Saving…", new ScreenRect(10, 250, 100, 16), 0.9)] : (IReadOnlyList<ScreenText>)[]);

        // The model sees the text once; then it goes away.
        var line = TextLine("Saving…", 100);
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == "Click the saving message"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (!call.ArgAt<ScreenState>(1).Elements.Contains(line))
                {
                    return new AgentAction(AgentActionType.Fail, null, null, "Gone");
                }

                shown = false;
                return new AgentAction(AgentActionType.Click, ActionTarget.Element(line.Id), null, "Found it");
            });

        var result = await NewRunner(TimeSpan.FromSeconds(5)).RunAsync(1234, "Shop", Steps("expect no saving message"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(2);
    }

    // Exact text in quotes is checked on the computer: no Gemini call, and it works on text Gemini never sees, like an email (#139).
    [Theory]
    [InlineData("expect \"wrong password\"", StepOutcome.Done, "\"wrong password\" is shown")]
    [InlineData("expect \"Results for cats\"", StepOutcome.Done, "\"Results for cats\" is shown")]
    [InlineData("expect \"ana@example.com\"", StepOutcome.Done, "\"ana@example.com\" is shown")]
    [InlineData("expect \"Welcome back\"", StepOutcome.CheckFailed, "I can't find \"Welcome back\" on this screen.")]
    [InlineData("expect no \"Welcome back\"", StepOutcome.Done, "VERA sees no \"Welcome back\" on this screen")]
    [InlineData("expect no \"Results for cats\"", StepOutcome.CheckFailed, "\"Results for cats\" is still shown.")]
    public async Task Exact_text_is_checked_without_asking_Gemini(string line, StepOutcome outcome, string message)
    {
        ScreenHasText("Wrong password. Signed in as ana@example.com");

        var result = await RunAsync(line);

        result.Steps[0].Outcome.ShouldBe(outcome);
        result.Steps[0].Message.ShouldBe(message);
        await ModelWasAsked(0);
    }

    // Apps and text recognition write ’ and …; testers type ' and ...; and a line may have two spaces where the tester types one.
    [Theory]
    [InlineData("Couldn’t save the note…", "expect \"couldn't save the note...\"")]
    [InlineData("Couldn't  save", "expect \"Couldn’t save\"")]
    [InlineData("\"Draft\" saved", "expect \"“Draft” saved\"")]
    public async Task Exact_text_ignores_how_quotes_dots_and_spaces_are_typed(string onScreen, string line)
    {
        ScreenHasText(onScreen);

        var result = await RunAsync(line);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
    }

    [Fact]
    public async Task Exact_text_that_shows_up_while_waiting_is_found()
    {
        var shown = false;
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => shown ? [new ScreenText("Saved", new ScreenRect(10, 250, 100, 16), 0.9)] : (IReadOnlyList<ScreenText>)[]);

        var waiting = NewRunner(TimeSpan.FromSeconds(5)).RunAsync(1234, "Shop", Steps("expect \"Saved\""), null, null, null, Ct);
        await Task.Delay(200, Ct);
        shown = true;

        (await waiting).Steps[0].Outcome.ShouldBe(StepOutcome.Done);
    }

    // Text is read only for checks: clicking, typing and keys don't need it, and the AI can't click text anyway.
    [Fact]
    public async Task Steps_that_act_do_not_read_text()
    {
        ScreenHasText("Item added to cart.");

        await RunAsync("click the search button", "press enter");

        await _reader!.DidNotReceiveWithAnyArgs().ReadAsync(default, Ct);
        await _llm.Received(1).DecideNextActionAsync(
            Arg.Any<TestTask>(), Arg.Is<ScreenState>(s => !s.Elements.Any(TextLines.Is)), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    // A clock or a percentage changes on every reading; asking the AI again each time would use up its quota.
    [Fact]
    public async Task Numbers_that_tick_do_not_make_VERA_ask_again()
    {
        var reads = 0;
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => [new ScreenText($"Updated {++reads} s ago", new ScreenRect(10, 250, 150, 16), 0.9)]);

        var result = await RunWaitingAsync("expect the saved message");

        result.Steps[0].Outcome.ShouldBe(StepOutcome.CheckFailed);
        reads.ShouldBeGreaterThan(2);
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task New_text_makes_VERA_ask_again()
    {
        var reads = 0;
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++reads < 3
                ? [new ScreenText($"Updated {reads} s ago", new ScreenRect(10, 250, 150, 16), 0.9)]
                : (IReadOnlyList<ScreenText>)[new ScreenText($"Updated {reads} s ago", new ScreenRect(10, 250, 150, 16), 0.9), new ScreenText("Saved", new ScreenRect(10, 200, 60, 16), 0.9)]);
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == "Click the saved message"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<ScreenState>(1).Elements.FirstOrDefault(e => e.Name == "Saved") is { } saved
                ? new AgentAction(AgentActionType.Click, ActionTarget.Element(saved.Id), null, "Found it")
                : new AgentAction(AgentActionType.Fail, null, null, "Not there"));

        var result = await NewRunner(TimeSpan.FromSeconds(5)).RunAsync(1234, "Shop", Steps("expect the saved message"), null, null, null, Ct);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        await ModelWasAsked(2);
    }

    // The line it waits on changes its number, then goes: "Uploading 10%", "Uploading 50%", nothing. Gone only at the end.
    [Fact]
    public async Task Text_whose_number_changes_is_gone_only_when_it_goes()
    {
        var reads = 0;
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++reads switch
            {
                1 => [new ScreenText("Uploading 10%", new ScreenRect(10, 250, 150, 16), 0.9)],
                2 => [new ScreenText("Uploading 50%", new ScreenRect(10, 250, 150, 16), 0.9)],
                _ => (IReadOnlyList<ScreenText>)[],
            });
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == "Click the uploading message"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<ScreenState>(1).Elements.FirstOrDefault(e => e.Name.StartsWith("Uploading", StringComparison.Ordinal)) is { } line
                ? new AgentAction(AgentActionType.Click, ActionTarget.Element(line.Id), null, "Found it")
                : new AgentAction(AgentActionType.Fail, null, null, "Gone"));

        var result = await NewRunner(TimeSpan.FromSeconds(5)).RunAsync(1234, "Shop", Steps("expect no uploading message"), null, null, null, Ct);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        reads.ShouldBeGreaterThanOrEqualTo(3);
    }

    [Fact]
    public async Task An_action_that_fails_is_a_step_not_done_and_not_a_stopped_run()
    {
        _adapter.ClickAsync(Arg.Any<ActionTarget>(), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new ActionFailedException("Element 2 is not on the latest screen.")));

        var result = await RunAsync("click the search button");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.StoppedBy.ShouldBeNull();
        result.Steps[0].Message.ShouldBe("Element 2 is not on the latest screen.");
    }

    [Fact]
    public async Task Unknown_keys_are_reported_when_the_step_runs()
    {
        _adapter.PressKeyAsync("entr", Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidKeyComboException("Unknown key \"entr\".")));

        var result = await RunAsync("press entr");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[0].Message.ShouldBe("Unknown key \"entr\". To press something on the screen, write click entr.");
    }

    // #31: the tester looks at these pictures for the black boxes; for a model elsewhere they are covered like the model's.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Saved_screenshots_are_covered_only_for_a_model_elsewhere(bool hosted)
    {
        ScreenHasText("Write to ana@example.com");
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, textReader: _reader, hideWords: hosted ? [] : null);

        var result = await runner.RunAsync(1234, "Shop", Steps("click the search button"), null, null, null, Ct);

        using var saved = SKBitmap.Decode(result.Steps[0].ScreenshotPath);
        saved.GetPixel(60, 257).ShouldBe(hosted ? SKColors.Black : SKColors.White);
    }

    [Fact]
    public async Task A_face_is_covered_on_the_saved_screenshots()
    {
        ScreenHasText("Orders");
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new FoundPicture(PictureKind.Face, new ScreenRect(50, 200, 60, 60))]);
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, textReader: _reader, hideWords: [], pictures: finder);

        var result = await runner.RunAsync(1234, "Shop", Steps("click the search button"), null, null, null, Ct);

        using var saved = SKBitmap.Decode(result.Steps[0].ScreenshotPath);
        saved.GetPixel(80, 202).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task Each_step_saves_a_screenshot_in_the_runs_folder()
    {
        var result = await RunAsync("click the search button", "expect the results");

        result.Folder.ShouldStartWith(Path.GetFullPath(_output));
        result.Steps.Select(s => Path.GetFileName(s.ScreenshotPath)).ShouldBe(["01.png", "02.png"]);
        result.Steps.ShouldAllBe(s => File.Exists(s.ScreenshotPath));
    }

    [Fact]
    public async Task Two_runs_in_the_same_second_keep_their_own_screenshots()
    {
        var first = await RunAsync("click the search button");
        var second = await RunAsync("click the search button");

        second.Folder.ShouldNotBe(first.Folder);
        File.Exists(first.Steps[0].ScreenshotPath).ShouldBeTrue();
        File.Exists(second.Steps[0].ScreenshotPath).ShouldBeTrue();
    }

    [Fact]
    public async Task A_run_whose_folder_cannot_be_made_stops_without_a_step()
    {
        // A file where the output folder should be: no folder can be made under it.
        Directory.CreateDirectory(Path.GetDirectoryName(_output)!);
        await File.WriteAllTextAsync(_output, "", Ct);
        try
        {
            var result = await RunAsync("press enter");

            result.Verdict.ShouldBe(Verdict.Inconclusive);
            result.StoppedBy.ShouldNotBeNull();
            result.Steps.ShouldBeEmpty();
            await _adapter.DidNotReceiveWithAnyArgs().PressKeyAsync(default!, Ct);
        }
        finally
        {
            File.Delete(_output);
        }
    }

    [Fact]
    public async Task Each_step_is_reported_as_soon_as_it_is_finished()
    {
        var reported = new ListProgress<StepResult>();

        await NewRunner().RunAsync(1234, "Shop", Steps("click the search button", "press enter"), null, reported, null, Ct);

        reported.Items.Select(s => s.Number).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task A_running_step_tells_what_VERA_is_doing()
    {
        var told = new ListProgress<StepActivity>();

        await NewRunner().RunAsync(1234, "Shop", Steps("click the search button", "press enter"), null, null, told, Ct);

        told.Items.Select(a => (a.Number, a.Phase)).ShouldBe([
            (1, StepPhase.Reading), (1, StepPhase.Finding), (1, StepPhase.Acting),
            (2, StepPhase.Reading), (2, StepPhase.Acting)]);
        told.Items[0].Step.ToString().ShouldBe("click the search button");
    }

    [Fact]
    public async Task A_step_waiting_for_a_slow_app_tells_it_is_waiting()
    {
        ScreensShow(Screen("Shop", Window, SearchButton with { IsEnabled = false }), Screen("Shop", Window, SearchButton));
        var told = new ListProgress<StepActivity>();

        await NewRunner(TimeSpan.FromMilliseconds(500)).RunAsync(1234, "Shop", Steps("click the search button"), null, null, told, Ct);

        told.Items.Select(a => a.Phase).ShouldBe([StepPhase.Reading, StepPhase.Finding, StepPhase.Waiting, StepPhase.Acting]);
    }

    [Fact]
    public async Task Checking_the_title_asks_no_model_so_it_never_tells_finding()
    {
        var told = new ListProgress<StepActivity>();

        await NewRunner().RunAsync(1234, "Shop", Steps("expect title contains \"cats\""), null, null, told, Ct);

        told.Items.Select(a => a.Phase).ShouldBe([StepPhase.Reading]);
    }

    [Fact]
    public async Task Each_step_says_how_long_it_took()
    {
        var result = await NewRunner(pause: TimeSpan.FromMilliseconds(50)).RunAsync(1234, "Shop", Steps("press enter"), null, null, null, Ct);

        // On Windows a 50 ms wait can end a little early (49.04 ms seen).
        result.Steps[0].Duration.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(40));
    }

    // Pure Computer Vision asks the model for the elements of every screen: when one is called what the step says, a second question which one is meant only takes time.
    [Theory]
    [InlineData("click Insert", 5)]
    [InlineData("click the insert tab", 5)]
    [InlineData("click the Insert TabItem", 5)]
    [InlineData("click shapes", 6)]
    [InlineData("double click the shapes button", 6)]
    [InlineData("hover over Shapes", 6)]
    public async Task An_element_called_what_the_step_says_is_used_without_asking(string line, int id)
    {
        ScreenShows(Window, Seen(5, "TabItem", "Insert"), Seen(6, "Button", "Shapes"), Seen(7, "Button", "Insert picture"));

        var result = await RunAsync(line);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps[0].Message.ShouldEndWith($"(element {id})");
        await ModelWasAsked(0);
    }

    [Theory]
    [InlineData("click Share")]
    [InlineData("click the share button")]
    [InlineData("click the green insert")]
    [InlineData("click the insert button")]
    [InlineData("expect Insert")]
    [InlineData("type \"cats\" into Insert")]
    public async Task When_the_name_doesnt_settle_it_the_model_is_asked(string line)
    {
        ScreenShows(Window, Seen(5, "TabItem", "Insert"), Seen(6, "Button", "Share"), Seen(7, "Button", "Share"));

        await RunAsync(line);

        await ModelWasAsked(1);
    }

    [Fact]
    public async Task Typing_goes_into_the_field_with_the_name_not_the_button()
    {
        ScreenShows(Window, Seen(5, "Button", "Search"), Seen(6, "Edit", "Search"));

        await RunAsync("type \"cats\" into search");

        await _adapter.Received(1).TypeAsync(ActionTarget.Element(6), "cats", Arg.Any<CancellationToken>());
        await ModelWasAsked(0);
    }

    // The system's list can hold hidden and repeated names, so there the model still decides.
    [Fact]
    public async Task Elements_the_system_listed_still_go_to_the_model()
    {
        ScreenShows(Window, new UiElement(5, "TabItem", "Insert", new ScreenRect(110, 110, 60, 20), true, "i"));

        await RunAsync("click Insert");

        await ModelWasAsked(1);
    }

    // The app gets its time to react while the screenshot is covered and saved, not after it.
    [Fact]
    public async Task The_screenshot_is_saved_while_the_app_reacts()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await Task.Delay(400, Ct);
            return (IReadOnlyList<ScreenText>)[];
        });
        var runner = new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.FromMilliseconds(1000), TimeSpan.Zero, textReader: reader, hideWords: []);

        var result = await runner.RunAsync(1234, "Shop", Steps("press enter"), null, null, null, Ct);

        result.Steps[0].ScreenshotPath.ShouldNotBeNull();
        // Covering reads twice, 0.8 s: after the pause it would be 1.8 s.
        result.Steps[0].Duration.ShouldBeInRange(TimeSpan.FromMilliseconds(990), TimeSpan.FromMilliseconds(1700));
    }

    [Fact]
    public async Task A_closed_app_throws_before_any_step()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("The app is closed or has no window.")));

        await Should.ThrowAsync<InvalidOperationException>(() => RunAsync("press enter"));
        await _adapter.DidNotReceiveWithAnyArgs().PressKeyAsync(default!, Ct);
    }

    [Theory]
    [InlineData("type \"hello\" into the main writing area")]
    [InlineData("type \"hello\" into the app")]
    public async Task Writing_in_the_app_needs_no_model_in_an_editor(string line)
    {
        ScreenShows(Window, SearchBox, EditorPage);

        var result = await RunKnowingAsync("Notepad.exe", line);

        result.Verdict.ShouldBe(Verdict.Passed);
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(2), "hello", Arg.Any<CancellationToken>());
        await ModelWasAsked(0);
        result.Steps[0].Found.ShouldNotBeNull().Single().Reason.ShouldBe("The main place to write in this text editor.");
    }

    [Fact]
    public async Task Checking_what_an_editors_page_contains_needs_no_model()
    {
        ScreenShows(Window, SearchBox, EditorPage with { Value = "hello" });
        ScreenHasText("hello");

        (await RunKnowingAsync("Notepad.exe", "expect the main writing area contains \"hello\"")).Verdict.ShouldBe(Verdict.Passed);
        (await RunKnowingAsync("Notepad.exe", "expect the main writing area contains \"bye\"")).Verdict.ShouldBe(Verdict.Failed);
        await ModelWasAsked(0);
    }

    // In a check these words mean the whole window: the text may be anywhere in it, not only on the page.
    [Theory]
    [InlineData("the app")]
    [InlineData("the application")]
    [InlineData("the window")]
    public async Task Checking_what_the_app_contains_asks_the_model(string what)
    {
        ScreenShows(Window, SearchBox, EditorPage with { Value = "hello" });
        ScreenHasText("hello");
        ModelPoints(what, 2);

        (await RunKnowingAsync("Notepad.exe", $"expect {what} contains \"hello\"")).Verdict.ShouldBe(Verdict.Passed);

        await ModelWasAsked(1);
    }

    // In a chat "the page" is where the messages are, not the box they are written in. The model is asked, also in a browser that shows a chat.
    [Theory]
    [InlineData("WhatsApp.exe", "WhatsApp", "the page")]
    [InlineData("WhatsApp.exe", "WhatsApp", "the document")]
    [InlineData("WhatsApp.exe", "WhatsApp", "the main page")]
    [InlineData("chrome.exe", "Slack - Google Chrome", "the page")]
    public async Task A_message_that_was_not_sent_doesnt_pass_a_check_of_a_chats_page(string app, string title, string what)
    {
        ScreensShow(Screen(title, Window, Messages, MessageBox with { Value = "hello" }));
        ModelPoints(what, 1);

        (await RunKnowingAsync(app, "press enter", $"expect {what} contains \"hello\"")).Verdict.ShouldBe(Verdict.Failed);

        await ModelWasAsked(1);
    }

    [Theory]
    [InlineData("WhatsApp.exe", "WhatsApp")]
    [InlineData("chrome.exe", "Slack - Google Chrome")]
    public async Task A_message_that_was_sent_passes_a_check_of_a_chats_page(string app, string title)
    {
        ScreensShow(Screen(title, Window, Messages with { Value = "hello" }, MessageBox));
        ModelPoints("the page", 1);

        (await RunKnowingAsync(app, "press enter", "expect the page contains \"hello\"")).Verdict.ShouldBe(Verdict.Passed);

        await ModelWasAsked(1);
    }

    [Theory]
    [InlineData("WhatsApp.exe", "WhatsApp")]
    [InlineData("chrome.exe", "Slack - Google Chrome")]
    public async Task What_a_chats_main_writing_area_contains_needs_no_model(string app, string title)
    {
        ScreensShow(Screen(title, Window, Messages, MessageBox with { Value = "hello" }));

        (await RunKnowingAsync(app, "expect the main writing area contains \"hello\"")).Verdict.ShouldBe(Verdict.Passed);

        await ModelWasAsked(0);
    }

    [Theory]
    [InlineData("the page")]
    [InlineData("the document")]
    public async Task What_an_editors_page_contains_is_still_checked_without_the_model(string what)
    {
        ScreenShows(Window, SearchBox, EditorPage with { Value = "hello" });

        (await RunKnowingAsync("Notepad.exe", $"expect {what} contains \"hello\"")).Verdict.ShouldBe(Verdict.Passed);
        (await RunKnowingAsync("Notepad.exe", $"expect {what} contains \"bye\"")).Verdict.ShouldBe(Verdict.Failed);

        await ModelWasAsked(0);
    }

    // Only a place to write into: another step, another description, an app of another kind and a runner without knowledge ask as before.
    [Theory]
    [InlineData("Notepad.exe", "click the page")]
    [InlineData("Notepad.exe", "expect the page")]
    [InlineData("Notepad.exe", "type \"hello\" into the notes")]
    [InlineData("Shop.exe", "type \"hello\" into the page")]
    [InlineData(null, "type \"hello\" into the page")]
    public async Task Anything_else_still_asks_the_model(string? app, string line)
    {
        ScreenShows(Window, SearchBox, EditorPage);
        ModelPoints("the page", 2);
        ModelPoints("the notes", 2);

        (await RunKnowingAsync(app, line)).Verdict.ShouldBe(Verdict.Passed);

        await ModelWasAsked(1);
    }

    [Fact]
    public async Task Without_knowledge_the_model_finds_the_main_place()
    {
        ScreenShows(Window, SearchBox, EditorPage);
        ModelPoints("the page", 2);

        await NewRunner().RunAsync(1234, "Shop", Steps("type \"hello\" into the page"), null, null, null, Ct, appName: "Notepad.exe");

        await ModelWasAsked(1);
    }

    [Fact]
    public async Task A_remembered_main_place_comes_first()
    {
        ScreenShows(Window, SearchBox, EditorPage);
        var runner = new StepRunner(
            _ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, memoryDirectory: Path.Combine(_output, "memory"), knowledge: UiKnowledge.Default);

        var first = await runner.RunAsync(1234, "Shop", Steps("type \"hello\" into the page"), null, null, null, Ct, appName: "Notepad.exe");
        var second = await runner.RunAsync(1234, "Shop", Steps("type \"hello\" into the page"), null, null, null, Ct, appName: "Notepad.exe");

        first.Steps[0].Found.ShouldNotBeNull().Single().FromMemory.ShouldBeFalse();
        second.Steps[0].Found.ShouldNotBeNull().Single().FromMemory.ShouldBeTrue();
        await ModelWasAsked(0);
    }

    // Read with OCR, the list has lines of text, not fields: the locator is asked where the place is.
    [Fact]
    public async Task On_a_picture_read_with_OCR_the_locator_finds_the_main_place()
    {
        var locating = Locating(EditorPage);
        LocatorFinds(locating, "the page", Seen(7, "Document", "Page") with { Bounds = EditorPage.Bounds });
        var runner = new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision, knowledge: UiKnowledge.Default);

        await runner.RunAsync(1234, "Shop", Steps("type \"hello\" into the page"), null, null, null, Ct, appName: "Notepad.exe");

        await locating.Received(1).LocateAsync("the page", Arg.Any<LocateCare>(), true, Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>());
        await locating.Received(1).TypeAsync(ActionTarget.Element(7), "hello", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_model_hears_that_VERA_will_type()
    {
        await RunKnowingAsync("Shop.exe", "type \"cats\" into the search box");

        await _llm.Received().DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Description.StartsWith("Click the search box\n", StringComparison.Ordinal)
                && t.Description.Contains("VERA will type text into it.") && t.Goal == null),
            Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_check_gets_no_advice()
    {
        await NewKnowingRunner(_adapter).RunAsync(1234, "Shop", Steps("expect the results"), null, null, null, Ct, goal: "Find cats");

        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Description == "Click the results"),
            Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task Without_knowledge_a_goal_sends_nothing_with_the_list()
    {
        await NewRunner().RunAsync(1234, "Shop", Steps("click the magnifier"), null, null, null, Ct, goal: "Find cats");

        await _llm.Received().DecideNextActionAsync(
            Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
        await _llm.DidNotReceive().DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Goal != null || t.Description != "Click the magnifier"),
            Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Without_knowledge_a_goal_sends_nothing_to_the_locator()
    {
        var locating = Locating();
        LocatorFinds(locating, "the Save button", Seen(8, "Button", "Save"));

        await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision, textReader: _reader)
            .RunAsync(1234, "Shop", Steps("click the Save button"), null, null, null, Ct, goal: "Find cats");

        await locating.Received().LocateAsync("the Save button", Arg.Any<LocateCare>(), false, Arg.Any<CancellationToken>());
        await locating.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, default(LocateHint), Ct);
    }

    // The picture changed while VERA asked, so the model is asked again: with what it was told the first time.
    [Fact]
    public async Task Asked_again_after_the_picture_changed_the_locator_gets_the_same_hint()
    {
        var locating = Locating();
        LocatorFinds(locating, "the delete button", Seen(1, "Button", "Delete"));
        var hints = HintsFor(locating);

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("click the delete button"), _ => Task.FromResult(true), null, null, Ct, goal: "Remove the cat");

        result.Verdict.ShouldBe(Verdict.Passed);
        hints.Count.ShouldBe(2);
        hints[0].ShouldNotBeNull().Goal.ShouldBe("Remove the cat");
        hints[1].ShouldBe(hints[0]);
        await locating.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
    }

    [Fact]
    public async Task A_name_the_screen_shows_twice_is_told_to_the_model()
    {
        var locating = Locating(
            Drawn(1, VisionRoles.ReadText, "Continue", new ScreenRect(110, 110, 80, 20)), Drawn(2, VisionRoles.ReadText, "Continue", new ScreenRect(100, 300, 80, 20)));
        LocatorFinds(locating, "the Continue button", Drawn(2, VisionRoles.ReadText, "Continue", new ScreenRect(100, 300, 80, 20)));
        var hints = HintsFor(locating);

        await NewKnowingRunner(locating).RunAsync(1234, "Shop", Steps("click the Continue button", "expect \"Continue\""), _ => Task.FromResult(true), null, null, Ct);

        hints[0].ShouldNotBeNull().Advice.ShouldContain("\"Continue\" is on the screen 2 times.");
    }

    // The menu closed while VERA asked: what opened it is looked for again as its own step looked for it.
    [Fact]
    public async Task What_opened_a_menu_is_looked_for_again_with_its_own_hint()
    {
        var locating = Locating();
        var item = Seen(2, "MenuItem", "Delete");
        LocatorFinds(locating, "the File button", Seen(1, "Button", "File"));
        var into = _locatedInto;
        var asked = 0;
        locating.LocateAsync("the delete entry", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            // Gone at the second question: the menu closed.
            if (++asked == 2)
            {
                return new LocateResult(null, "Not there.", false);
            }

            into(item);
            return new LocateResult(item, "Found it", false);
        });
        var hints = HintsFor(locating);

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("click the File button", "click the delete entry"), _ => Task.FromResult(true), null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        var file = hints.Where(h => h!.Advice.Contains("A button is", StringComparison.Ordinal)).ToList();
        file.Count.ShouldBe(2);
        file[1].ShouldBe(file[0]);
        await locating.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
    }

    [Fact]
    public async Task A_typed_secret_is_hidden_in_the_goal_the_model_gets_with_the_list()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        var asked = new List<TestTask>();
        _llm.DecideNextActionAsync(Arg.Do<TestTask>(asked.Add), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "Found it"), new AgentAction(AgentActionType.Click, ActionTarget.Element(2), null, "Found it"));

        await NewKnowingRunner(_adapter).RunAsync(
            1234, "Shop", Steps("type \"{{secret:pw}}\" into the search box", "click the magnifier"), null, null, null, Ct, goal: "Log in with s3cret");

        asked[^1].Description.ShouldBe("Click the magnifier\nVERA will click it.");
        asked[^1].Goal.ShouldBe("Log in with ***");
    }

    [Fact]
    public async Task A_typed_secret_is_hidden_in_the_goal_the_locator_gets()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        var locating = Locating(EditorPage);
        LocatorFinds(locating, "the search box", Seen(7, "Edit", "Search"));
        LocatorFinds(locating, "the Save button", Seen(8, "Button", "Save"));
        var hints = new List<LocateHint?>();
        locating.When(l => l.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()))
            .Do(call => hints.Add(call.ArgAt<LocateHint?>(3)));

        await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("type \"{{secret:pw}}\" into the search box", "click the Save button"), null, null, null, Ct, goal: "Log in with s3cret");

        var last = hints[^1].ShouldNotBeNull();
        last.Goal.ShouldBe("Log in with ***");
        last.Advice.ShouldBe("VERA will click it.\nA button is a small area with a word or an icon to press.");
    }

    // The tester ticked that nothing typed goes to the model.
    [Fact]
    public async Task Hidden_typing_isnt_told_to_the_locator()
    {
        var locating = Locating();
        LocatorFinds(locating, "the search box", Seen(7, "Edit", "Search"));
        LocatorFinds(locating, "the notes", Seen(8, "Edit", "Notes"));
        var hints = HintsFor(locating);

        await NewCoveringRunner(locating).RunAsync(
            1234, "Shop", Steps("type \"cats\" into the search box", "type \"dogs\" into the notes"), null, null, null, Ct);

        hints.Select(h => (h!.Typing, h.Next)).ShouldBe([("[hidden]", "type \"[hidden]\" into the notes"), ("[hidden]", null)]);
    }

    [Theory]
    [InlineData("0722 333 444", "[hidden]")]
    [InlineData("cats", "cats")]
    public async Task Hidden_numbers_arent_told_to_the_locator(string text, string? told)
    {
        var locating = Locating();
        LocatorFinds(locating, "the search box", Seen(7, "Edit", "Search"));
        var hints = HintsFor(locating);

        await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, textReader: _reader, hideWords: [], mode: InteractionMode.Vision,
                privacy: new PrivacyChoice { Kinds = CoverKinds.Numbers }, knowledge: UiKnowledge.Default)
            .RunAsync(1234, "Shop", Steps($"type \"{text}\" into the search box"), null, null, null, Ct);

        hints.ShouldHaveSingleItem()!.Typing.ShouldBe(told);
    }

    // Notepad's page, as Gemini Flash Lite gives it: typing into it was refused, because a button can't take text.
    [Fact]
    public async Task Typing_into_a_page_the_model_calls_a_button_works()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the Document", Drawn(1, "Button", "Document", new ScreenRect(100, 140, 400, 250)));
        var hints = HintsFor(locating);

        var result = await RunKnowingAsync(locating, "type \"hello\" into the Document");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("typed into text area \"Document\" (element 1)");
        await locating.Received(1).TypeAsync(ActionTarget.Element(1), "hello", Arg.Any<CancellationToken>());
        hints.Count.ShouldBe(1);
        Saved(result).ShouldNotBeNull().Role.ShouldBe("Document");
    }

    [Fact]
    public async Task A_pick_that_doesnt_fit_is_looked_for_once_more()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the notes", Tab, Drawn(2, "Edit", "Notes", new ScreenRect(110, 200, 200, 24)));
        var hints = HintsFor(locating);

        var result = await RunKnowingAsync(locating, "type \"hello\" into the notes");

        result.Verdict.ShouldBe(Verdict.Passed);
        await locating.Received(1).TypeAsync(Arg.Any<ActionTarget>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await locating.Received(1).TypeAsync(ActionTarget.Element(2), "hello", Arg.Any<CancellationToken>());
        hints.Count.ShouldBe(2);
        hints[0].ShouldNotBeNull().Advice.ShouldNotContain("didn't fit");
        hints[1].ShouldNotBeNull().Advice.ShouldContain("Your last answer didn't fit: a tab can't take text.");
        Saved(result).ShouldNotBeNull().Name.ShouldBe("Notes");
        SavedReason(result).ShouldBe("Found it");
    }

    [Fact]
    public async Task With_the_list_a_pick_that_doesnt_fit_is_asked_about_once_more()
    {
        ModelAnswersInTurn(SearchButton.Id, SearchBox.Id);

        var result = await RunKnowingAsync("Shop.exe", "type \"cats\" into the notes");

        result.Steps[0].Message.ShouldBe("typed into field \"Search\" (element 1)");
        await ModelWasAsked(2);
        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Description.Contains("didn't fit: a button can't take text.")),
            Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_place_in_the_wrong_part_of_a_chat_is_looked_for_once_more()
    {
        var locating = Locating();
        LocatorAnswers(
            locating, "the main writing area", Drawn(1, "Edit", "Search", new ScreenRect(110, 105, 200, 20)), Drawn(2, "Edit", "Message", new ScreenRect(110, 370, 300, 24)));

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("type \"hello\" into the main writing area"), null, null, null, Ct, appName: "Slack.exe");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("typed into field \"Message\" (element 2)");
    }

    [Theory]
    [InlineData("click the start area", ClickKind.Left)]
    [InlineData("double click the start area", ClickKind.DoubleClick)]
    public async Task The_same_big_button_twice_is_clicked(string line, ClickKind kind)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton);
        var hints = HintsFor(locating);

        var result = await RunKnowingAsync(locating, line);

        result.Verdict.ShouldBe(Verdict.Passed);
        hints.Count.ShouldBe(2);
        await locating.Received(1).ClickAsync(ActionTarget.Element(1), kind, Arg.Any<CancellationToken>());
        Saved(result).ShouldNotBeNull().Name.ShouldBe("Start");
    }

    // The same name somewhere else is another button: the model isn't sure which one it means.
    [Theory]
    [InlineData("Start")]
    [InlineData("")]
    public async Task Two_big_buttons_with_the_same_name_in_two_places_stop_the_step(string name)
    {
        var left = Drawn(1, "Button", name, new ScreenRect(100, 100, 160, 300));
        var locating = Locating();
        LocatorAnswers(locating, "the start area", left, left with { Id = 2, Bounds = new ScreenRect(340, 100, 160, 300) });

        var result = await RunKnowingAsync(locating, "click the start area");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("VERA isn't sure what \"the start area\" is: it is too big for a button.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        Saved(result).ShouldBeNull();
    }

    [Fact]
    public async Task The_same_big_place_under_another_name_is_clicked()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton, Drawn(2, "MenuItem", "Begin", new ScreenRect(105, 100, 245, 200)));

        var result = await RunKnowingAsync(locating, "click the start area");

        result.Verdict.ShouldBe(Verdict.Passed);
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // The model was only told that a button can't take text, so its second answer says nothing about the place.
    [Fact]
    public async Task A_new_doubt_after_one_that_blocked_stops_the_step()
    {
        var button = Drawn(1, "Button", "Search", new ScreenRect(110, 105, 200, 20));
        var locating = Locating();
        LocatorAnswers(locating, "the main writing area", button, Drawn(2, "Edit", "Search", button.Bounds));

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("type \"hello\" into the main writing area"), null, null, null, Ct, appName: "Slack.exe");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe(
            "VERA isn't sure what \"the main writing area\" is: it isn't where the message box at the bottom is.");
        await locating.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    // A control drawn on a page makes it look like a web page, which isn't covered: the tab the model took back isn't one.
    [Fact]
    public async Task What_was_typed_is_covered_when_the_first_pick_was_refused()
    {
        ScreenHasText("Dear diary");
        var locating = Locating();
        LocatorAnswers(locating, "the notes", Tab, Drawn(2, "Document", "Notes", Window.Bounds));

        var result = await NewCoveringRunner(locating).RunAsync(1234, "Shop", Steps("type \"hello\" into the notes"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        using var saved = SKBitmap.Decode(result.Steps[0].ScreenshotPath);
        saved.GetPixel(60, 257).ShouldBe(SKColors.Black);
    }

    // The picture of a step that stops is saved too, with every box the model took back or VERA refused.
    [Theory]
    [InlineData("nothing")]
    [InlineData("the same tab")]
    [InlineData("another button")]
    [InlineData("gives up")]
    public async Task What_was_typed_is_covered_when_the_step_stops_after_a_refused_pick(string second)
    {
        ScreenHasText("Dear diary");
        var locating = Locating(Drawn(9, "Document", "Page", Window.Bounds));
        LocatorAnswers(locating, "the notes", Tab, second switch
        {
            "the same tab" => Tab,
            "another button" => Drawn(2, "Button", "Send", new ScreenRect(400, 350, 60, 20)),
            _ => null,
        });
        if (second == "gives up")
        {
            LocatorGivesUpAfter(locating, "the notes", Tab);
        }

        var result = await NewCoveringRunner(locating).RunAsync(1234, "Shop", Steps("type \"hello\" into the notes"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        using var saved = SKBitmap.Decode(result.Steps[0].ScreenshotPath);
        saved.GetPixel(60, 257).ShouldBe(SKColors.Black);
    }

    // A refused field is still a field, and what is typed in it is private.
    [Theory]
    [InlineData("Edit")]
    [InlineData("ComboBox")]
    [InlineData("Document")]
    public async Task What_was_typed_in_a_refused_field_stays_covered(string role)
    {
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("birthday present", new ScreenRect(10, 6, 200, 16), 0.9)]);
        var locating = Locating();
        LocatorAnswers(
            locating, "the main writing area", Drawn(1, role, "Search", new ScreenRect(110, 105, 200, 20)), Drawn(2, "Edit", "Message", new ScreenRect(110, 370, 300, 24)));

        var result = await NewCoveringRunner(locating).RunAsync(
            1234, "Shop", Steps("type \"hello\" into the main writing area"), null, null, null, Ct, appName: "Slack.exe");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("typed into field \"Message\" (element 2)");
        using var saved = SKBitmap.Decode(result.Steps[0].ScreenshotPath);
        saved.GetPixel(60, 13).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task Without_knowledge_a_big_button_is_clicked_at_once()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton);

        (await RunLocatingAsync(locating, "click the start area")).Verdict.ShouldBe(Verdict.Passed);

        await locating.Received(1).LocateAsync("the start area", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    // What VERA refused isn't in run.json either: a replay takes what is there without checking it, and would click it.
    [Fact]
    public async Task Two_picks_that_dont_fit_stop_the_step()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton, Drawn(2, "CheckBox", "Sound", new ScreenRect(350, 280, 140, 110)));
        var hints = HintsFor(locating);

        var result = await RunKnowingAsync(locating, "click the start area");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("VERA isn't sure what \"the start area\" is: it is too big for a check box.");
        hints.Count.ShouldBe(2);
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        Saved(result).ShouldBeNull();
        SavedReason(result).ShouldBe("It didn't fit.");
    }

    [Fact]
    public async Task A_pick_that_doesnt_fit_and_nothing_the_second_time_stops_the_step()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton, null);

        var result = await RunKnowingAsync(locating, "click the start area");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("VERA isn't sure what \"the start area\" is: it is too big for a button.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        Saved(result).ShouldBeNull();
        SavedReason(result).ShouldBe("Not there.");
    }

    [Fact]
    public async Task A_model_that_gives_up_on_the_second_look_stops_the_step()
    {
        var locating = Locating();
        LocatorGivesUpAfter(locating, "the start area", BigButton);

        var result = await RunKnowingAsync(locating, "click the start area");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        Saved(result).ShouldBeNull();
        SavedReason(result).ShouldBe("It didn't fit.");
    }

    // Also while the step may still wait: there is one second look, not one per reading.
    [Fact]
    public async Task Something_that_cant_take_text_twice_stops_the_step_after_two_questions()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the notes", Tab);
        var hints = HintsFor(locating);

        var result = await NewKnowingRunner(locating, TimeSpan.FromMilliseconds(300))
            .RunAsync(1234, "Shop", Steps("type \"hello\" into the notes"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("tab \"Notes\" can't take text. Describe the field or text area to type into.");
        hints.Count.ShouldBe(2);
        await locating.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_disabled_field_found_on_the_second_look_is_waited_for_without_asking_again()
    {
        var disabled = Screen("Shop", Window, SearchBox with { IsEnabled = false }, SearchButton);
        ScreensShow(disabled, disabled, Screen("Shop", Window, SearchBox, SearchButton));
        ModelAnswersInTurn(SearchButton.Id, SearchBox.Id);

        var result = await NewKnowingRunner(_adapter, TimeSpan.FromSeconds(1))
            .RunAsync(1234, "Shop", Steps("type \"cats\" into the notes"), null, null, null, Ct);

        result.Steps[0].Message.ShouldBe("typed into field \"Search\" (element 1)");
        await ModelWasAsked(2);
    }

    [Fact]
    public async Task A_field_found_on_the_second_look_that_stays_disabled_is_not_typed_into()
    {
        ScreenShows(Window, SearchBox with { IsEnabled = false }, SearchButton);
        ModelAnswersInTurn(SearchButton.Id, SearchBox.Id);

        var result = await RunKnowingAsync("Shop.exe", "type \"cats\" into the notes");

        result.Steps[0].Message.ShouldBe("field \"Search\" is disabled.");
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
        Saved(result).ShouldBeNull();
    }

    // Found again by its name, the big one refused first is not the small one the model pointed at.
    [Fact]
    public async Task A_disabled_second_pick_that_goes_away_doesnt_bring_back_the_refused_one()
    {
        var big = new UiElement(2, "Button", "Start", BigButton.Bounds, true, "start", Source: ElementSource.Vision);
        var small = new UiElement(3, "Button", "Start", new ScreenRect(400, 350, 60, 20), false, "start", Source: ElementSource.Vision);
        var both = Screen("Shop", Window, big, small);
        ScreensShow(both, both, Screen("Shop", Window, big));
        ModelAnswersInTurn(big.Id, small.Id);

        var result = await NewKnowingRunner(_adapter, TimeSpan.FromSeconds(1))
            .RunAsync(1234, "Shop", Steps("click the start area"), null, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive, result.Steps[0].Message);
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        await ModelWasAsked(2);
    }

    // Named word for word it needs no model, but it doesn't fit: the second look is a real question.
    [Fact]
    public async Task A_big_button_with_the_name_is_asked_about()
    {
        ScreenShows(Window, BigButton, Drawn(2, "Button", "Small", new ScreenRect(400, 350, 60, 20)));
        ModelPoints("the Start", 2);

        var result = await RunKnowingAsync("Shop.exe", "click Start");

        result.Steps[0].Message.ShouldBe("clicked button \"Small\" (element 2)");
        await ModelWasAsked(1);
    }

    [Fact]
    public async Task A_replay_doesnt_look_again()
    {
        var window = new DrawnBoxWindow(Window.Bounds);
        window.Draws("the start area", BigButton);
        var first = await NewKnowingRunner(window.Adapter).RunAsync(1234, "Shop", Steps("click the start area"), null, null, null, Ct, appName: "Shop");
        first.Verdict.ShouldBe(Verdict.Passed);
        var source = ReplaySource.Load(first.Folder);
        var again = new DrawnBoxWindow(Window.Bounds);

        var replay = await NewKnowingRunner(again.Adapter).RunAsync(1234, "Shop", source.Steps, null, null, null, Ct, appName: "Shop", replay: source);

        replay.Verdict.ShouldBe(Verdict.Passed);
        await again.Adapter.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await again.Adapter.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, default(LocateHint), Ct);
        await again.Adapter.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task A_remembered_pick_isnt_looked_for_again()
    {
        ScreenShows(Window, BigButton);
        ModelPoints("the start area", 1);
        var runner = new StepRunner(
            _ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, memoryDirectory: Path.Combine(_output, "memory"), knowledge: UiKnowledge.Default);
        Task<StepRunResult> Run() => runner.RunAsync(1234, "Shop", Steps("click the start area"), null, null, null, Ct, appName: "Shop.exe");

        (await Run()).Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(2);

        var second = await Run();

        second.Verdict.ShouldBe(Verdict.Passed);
        second.Steps[0].Found.ShouldNotBeNull().Single().FromMemory.ShouldBeTrue();
        await ModelWasAsked(2);
    }

    // Three buttons can say "Continue", and only one of them can be pressed: the model doesn't always see which.
    [Theory]
    [InlineData("click the Continue button", true)]
    [InlineData("double click the Continue button", true)]
    [InlineData("click the Continue button", false)]
    public async Task A_greyed_out_pick_is_asked_about_when_its_name_is_somewhere_else_too(string line, bool secondFindsIt)
    {
        var (locating, grey, on) = TwoContinues("#b3b3b3", "#101010");
        LocatorAnswers(locating, "the Continue button", grey, secondFindsIt ? on : grey);
        var hints = HintsFor(locating);

        var result = await NewKnowingRunner(locating).RunAsync(1234, "Shop", Steps(line), _ => Task.FromResult(true), null, null, Ct);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        hints.Count.ShouldBe(2);
        hints[1].ShouldNotBeNull().Advice.ShouldContain("Your last answer didn't fit: it looks greyed out, and another place with the same name doesn't.");
        result.Steps[0].Detour.ShouldBe(secondFindsIt ? null : "What VERA clicked looks greyed out, so the click may have done nothing.");
        await locating.Received(1).ClickAsync(ActionTarget.Element(secondFindsIt ? 4 : 3), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    // A click on what is greyed out does nothing, and the step would say it is done. When the step gives only the name, the place that isn't greyed out is meant as well.
    [Theory]
    [InlineData("the Continue button", 2, "What VERA found first looks greyed out, so it used the place with the same name that doesn't.")]
    [InlineData("Continue", 2, "What VERA found first looks greyed out, so it used the place with the same name that doesn't.")]
    [InlineData("the Continue button under New card", 3, "What VERA clicked looks greyed out, so the click may have done nothing.")]
    public async Task A_busy_model_doesnt_leave_a_greyed_out_pick_unsaid(string target, int clicked, string detour)
    {
        var (locating, grey, _) = TwoContinues("#b3b3b3", "#101010");
        var into = _locatedInto;
        var asked = 0;
        locating.LocateAsync(target, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (asked++ > 0)
            {
                throw new HttpRequestException("The model is busy.");
            }

            into(grey);
            return new LocateResult(grey, "Found it", false);
        });

        var result = await NewKnowingRunner(locating).RunAsync(1234, "Shop", Steps($"click {target}"), _ => Task.FromResult(true), null, null, Ct);

        asked.ShouldBe(2);
        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        result.Steps[0].Detour.ShouldBe(detour);
        await locating.Received(1).ClickAsync(ActionTarget.Element(clicked), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    // The example text in an empty field is grey too, and its label often says the same.
    [Theory]
    [InlineData("type \"cats\" into the Continue box")]
    [InlineData("click the Continue box")]
    public async Task A_fields_grey_example_text_isnt_greyed_out(string line)
    {
        var (locating, grey, _) = TwoContinues("#b3b3b3", "#101010");
        LocatorFinds(locating, "the Continue box", grey with { Role = "Edit" });
        var hints = HintsFor(locating);

        var result = await NewKnowingRunner(locating).RunAsync(1234, "Shop", Steps(line), _ => Task.FromResult(true), null, null, Ct);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        hints.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("#101010", "#101010", "click the Continue button")] // neither looks off
    [InlineData("#b3b3b3", "#b3b3b3", "click the Continue button")] // the other one looks off too
    [InlineData("#b3b3b3", "#101010", "click the pale one")] // the step names neither
    public async Task Without_a_better_place_of_that_name_nothing_more_is_asked(string first, string second, string line)
    {
        var (locating, picked, _) = TwoContinues(first, second);
        LocatorFinds(locating, line["click ".Length..], picked);
        var hints = HintsFor(locating);

        var result = await NewKnowingRunner(locating).RunAsync(1234, "Shop", Steps(line), _ => Task.FromResult(true), null, null, Ct);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        hints.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("click the start area", "click button \"Delete account\"")]
    [InlineData("double click the start area", "double click button \"Delete account\"")]
    public async Task A_risky_name_found_on_the_second_look_still_asks(string line, string question)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton, Drawn(2, "Button", "Delete account", new ScreenRect(400, 350, 60, 20)));
        var hints = HintsFor(locating);
        var questions = new List<string>();

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps(line), what => { questions.Add(what); return Task.FromResult(true); }, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        questions.ShouldBe([question]);
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());

        // The question made a new reading, so where the button is was asked again: the old doubt was about another answer.
        hints.Count.ShouldBe(3);
        hints[1].ShouldNotBe(hints[0]);
        hints[2].ShouldBe(hints[0]);
    }

    // Asked again after the question, without the doubt, the model may go back to the box VERA refused. It can have the approved one's name.
    [Theory]
    [InlineData("click the start area")]
    [InlineData("double click the start area")]
    public async Task A_refused_pick_that_comes_back_after_the_question_is_not_clicked(string line)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigDelete, SmallDelete, BigDelete);
        var hints = HintsFor(locating);
        var questions = new List<string>();

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps(line), what => { questions.Add(what); return Task.FromResult(true); }, null, null, Ct);

        questions.Count.ShouldBe(1);
        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("What VERA found changed after the question (now button \"Delete account\"), so it did nothing.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        hints.Count.ShouldBe(3);
        hints[2].ShouldBe(hints[0]);

        // A replay would click what is recorded.
        Saved(result).ShouldBeNull();
    }

    // A third box, refused only after the question, is a control drawn on the page like the ones before it.
    [Fact]
    public async Task What_was_typed_is_covered_when_another_box_is_refused_after_the_question()
    {
        ScreenHasText("Dear diary");
        var locating = Locating(Drawn(9, "Document", "Page", Window.Bounds));
        LocatorAnswers(locating, "the start area", BigDelete, SmallDelete, Drawn(3, "Button", "Delete account", new ScreenRect(120, 300, 60, 20)));

        var result = await NewCoveringRunner(locating).RunAsync(1234, "Shop", Steps("click the start area"), _ => Task.FromResult(true), null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        using var saved = SKBitmap.Decode(result.Steps[0].ScreenshotPath);
        saved.GetPixel(60, 257).ShouldBe(SKColors.Black);
    }

    // Read again under another name, only a harmless one is still what was approved.
    [Theory]
    [InlineData("Button", "Delete account")]
    [InlineData("Hyperlink", "Red cross")]
    public async Task What_was_approved_after_a_refused_pick_is_clicked_at_its_place(string role, string name)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigDelete, SmallDelete, Drawn(3, role, name, SmallDelete.Bounds with { X = SmallDelete.Bounds.X + 3 }));

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("click the start area"), _ => Task.FromResult(true), null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        await locating.ReceivedWithAnyArgs(1).ClickAsync(default!, default, Ct);
        await locating.Received(1).ClickAsync(ActionTarget.Element(3), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // The step before opened the menu with its second pick: opening it again must not click the one refused then.
    [Fact]
    public async Task A_menu_is_not_opened_again_with_a_refused_pick()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the menu area", BigButton, Drawn(2, "Button", "Start", new ScreenRect(400, 350, 60, 20)), BigButton);
        LocatorAnswers(locating, "delete all", Drawn(3, "MenuItem", "Delete all", new ScreenRect(400, 300, 60, 20)), null);

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("click the menu area", "click delete all"), _ => Task.FromResult(true), null, null, Ct);

        result.Steps[1].Message.ShouldBe("menu \"Delete all\" isn't there any more after the question, so VERA did nothing.");
        await locating.ReceivedWithAnyArgs(1).ClickAsync(default!, default, Ct);
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("click the start area")]
    [InlineData("double click the start area")]
    public async Task A_never_do_name_found_on_the_second_look_is_not_clicked(string line)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigButton, Drawn(2, "Button", "Delete account", new ScreenRect(400, 350, 60, 20)));

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps(line), _ => Task.FromResult(true), null, null, Ct, proposedByVera: true);

        result.Steps.ShouldHaveSingleItem().Message.ShouldStartWith("Stopped: VERA doesn't act on button \"Delete account\"");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Nothing was done yet, and the app may offer another way to the same thing. A check, a refusal and a key VERA won't type are the test's result.
    [Theory]
    [InlineData("click the missing button", true)]
    [InlineData("double click the missing button", true)]
    [InlineData("hover over the missing button", true)]
    [InlineData("scroll down until the missing button", true)]
    [InlineData("click the off button", true)]
    [InlineData("type \"cats\" into the search button", true)]
    [InlineData("click the search button", false)]
    [InlineData("click the delete button", false)]
    [InlineData("expect the missing button", false)]
    [InlineData("type \"{{secret:none}}\" into the search box", false)]
    public async Task A_step_without_its_element_could_be_done_another_way(string line, bool could)
    {
        ScreenShows(Window, SearchBox, SearchButton, Results, Delete, new UiElement(5, "Button", "Off", new ScreenRect(110, 230, 60, 20), false, "off"));
        ModelPoints("the off button", 5);

        var result = await NewRunner().RunAsync(1234, "Shop", Steps(line), _ => Task.FromResult(false), null, null, Ct);

        result.Steps.ShouldHaveSingleItem().CouldTryAnotherWay.ShouldBe(could, result.Steps[0].Message);
    }

    // Two buttons can have the same name: only the model's words say which one it is.
    [Theory]
    [InlineData("click", "click", 2)]
    [InlineData("double click", "double click", 2)]
    [InlineData("click", "click", 1)]
    public async Task A_risky_click_says_which_of_two_places_it_means(string line, string doing, int places)
    {
        const string Secret = "hunter2";
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns(Secret);
        PlaceOption[] compared = [new($"Delete of Report A for {Secret}", "delete it"), new("Delete of Report B.", "delete it")];
        ModelAnswers("the delete button", new AgentAction(AgentActionType.Click, ActionTarget.Element(4), null, "It is there")
        {
            Compared = new ComparedPlaces(compared[^places..], places - 1, Sure: true),
        });
        var questions = new List<string>();

        await NewRunner().RunAsync(1234, "Shop", Steps("type \"{{secret:pw}}\" into the search box", $"{line} the delete button"), what =>
        {
            questions.Add(what);
            return Task.FromResult(false);
        }, null, null, Ct);

        questions.ShouldBe([$"{doing} button \"Delete account\"{(places == 1 ? "" : ". It means: Delete of Report B. Not: Delete of Report A for ***")}"]);
    }

    // The click lands on what the model first read as "Delete account", whatever it calls it now.
    [Theory]
    [InlineData("click the start area", "click item \"Card\", which the AI first called button \"Delete account\"", true)]
    [InlineData("double click the start area", "double click item \"Card\", which the AI first called button \"Delete account\"", true)]
    [InlineData("click the start area", "click item \"Card\", which the AI first called button \"Delete account\"", false)]
    public async Task A_risky_name_on_the_first_look_still_asks_when_the_place_is_the_same(string line, string question, bool approved)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigDelete, Drawn(2, "ListItem", "Card", BigDelete.Bounds));
        var questions = new List<string>();

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps(line), what => { questions.Add(what); return Task.FromResult(approved); }, null, null, Ct);

        questions.ShouldBe([question]);
        result.Verdict.ShouldBe(approved ? Verdict.Passed : Verdict.Inconclusive);
        await locating.Received(approved ? 1 : 0).ClickAsync(ActionTarget.Element(2), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("click the start area")]
    [InlineData("double click the start area")]
    public async Task A_never_do_name_on_the_first_look_stops_the_step_when_the_place_is_the_same(string line)
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigDelete, Drawn(2, "ListItem", "Card", BigDelete.Bounds));

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps(line), _ => Task.FromResult(true), null, null, Ct, proposedByVera: true);

        result.Steps.ShouldHaveSingleItem().Message.ShouldStartWith("Stopped: VERA doesn't act on button \"Delete account\"");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Somewhere else, the refused pick's name says nothing about what is clicked.
    [Fact]
    public async Task A_risky_name_refused_in_another_place_doesnt_ask()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the start area", BigDelete, Drawn(2, "ListItem", "Card", new ScreenRect(400, 350, 60, 20)));
        var questions = new List<string>();

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("click the start area"), what => { questions.Add(what); return Task.FromResult(true); }, null, null, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        questions.ShouldBeEmpty();
    }

    // What was risky isn't done a second time to open a menu again.
    [Fact]
    public async Task A_menu_first_called_something_risky_is_not_opened_again()
    {
        var locating = Locating();
        LocatorAnswers(locating, "the menu area", BigDelete, Drawn(2, "ListItem", "Menu", BigDelete.Bounds));
        LocatorAnswers(locating, "delete all", Drawn(3, "MenuItem", "Delete all", new ScreenRect(400, 350, 60, 20)), null);

        var result = await NewKnowingRunner(locating).RunAsync(
            1234, "Shop", Steps("click the menu area", "click delete all"), _ => Task.FromResult(true), null, null, Ct);

        result.Steps[1].Message.ShouldBe("menu \"Delete all\" isn't there any more after the question, so VERA did nothing.");
        await locating.ReceivedWithAnyArgs(1).ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task A_secret_typed_after_a_second_look_is_covered_where_it_was_typed()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        var field = Drawn(2, "Edit", "Notes", new ScreenRect(110, 200, 200, 24));
        var locating = Locating();
        LocatorAnswers(locating, "the notes", Tab, field);
        var trail = new SecretTrail();

        await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, trail: trail, mode: InteractionMode.Vision, knowledge: UiKnowledge.Default)
            .RunAsync(1234, "Shop", Steps("type \"{{secret:pw}}\" into the notes"), null, null, null, Ct);

        trail.FieldsInWindow(1234).ShouldBe([new ScreenRect(10, 100, 200, 24)]);
        await locating.Received(1).TypeAsync(ActionTarget.Element(2), "s3cret", Arg.Any<CancellationToken>());
    }

    // More than a quarter of the window: too big for a button.
    private static readonly UiElement BigButton = Drawn(1, "Button", "Start", new ScreenRect(100, 100, 250, 200));

    private static readonly UiElement BigDelete = BigButton with { Name = "Delete account" };

    private static readonly UiElement SmallDelete = Drawn(2, "Button", "Delete account", new ScreenRect(400, 350, 60, 20));

    private static readonly UiElement Tab = Drawn(1, "TabItem", "Notes", new ScreenRect(110, 105, 60, 20));

    private static UiElement Drawn(int id, string role, string name, ScreenRect bounds) =>
        new(id, role, name, bounds, true, $"vision:{role}:{name}", Source: ElementSource.Vision);

    // What run.json says the only step used; null when it says nothing was found.
    private static ElementRecord? Saved(StepRunResult result) =>
        RunRecordFile.Load(result.Folder).Steps.ShouldHaveSingleItem().Found.ShouldHaveSingleItem().Element;

    private static string SavedReason(StepRunResult result) =>
        RunRecordFile.Load(result.Folder).Steps.ShouldHaveSingleItem().Found.ShouldHaveSingleItem().Reason;

    private Task<StepRunResult> RunKnowingAsync(ILocatingAdapter locating, string line) =>
        NewKnowingRunner(locating).RunAsync(1234, "Shop", Steps(line), null, null, null, Ct);

    // The model points at these, one per question, whatever it is asked for.
    private void ModelAnswersInTurn(params int[] ids) =>
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(Points(ids[0]), [.. ids[1..].Select(Points)]);

    private static AgentAction Points(int id) => new(AgentActionType.Click, ActionTarget.Element(id), null, "Found it");

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private static List<StepCommand> Steps(params string[] lines) => [.. lines.Select(l => StepParser.Parse(l)!)];

    // No pause, and no waiting unless a test asks for it: each step reads once.
    private StepRunner NewRunner(TimeSpan? wait = null, TimeSpan? pause = null) =>
        new(_ => _adapter, _llm, _secrets, _output, pause ?? TimeSpan.Zero, wait ?? TimeSpan.Zero, textReader: _reader);

    [Fact]
    public async Task Steps_in_vision_mode_read_with_a_vision_target()
    {
        AppTarget? seen = null;
        var runner = new StepRunner(t => { seen = t; return _adapter; }, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision);

        await runner.RunAsync(1234, "Shop", Steps("click the search button"), null, null, null, Ct);

        seen.ShouldNotBeNull().Mode.ShouldBe(InteractionMode.Vision);
    }

    [Fact]
    public async Task In_pure_vision_a_click_asks_the_locator_even_when_one_line_has_the_name()
    {
        var save = ReadLine(1, "Save");
        var locating = Locating(save);
        LocatorFinds(locating, "Save", save);

        var result = await RunLocatingAsync(locating, "click Save");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("clicked text \"Save\" (element 1)");
        await locating.Received(1).LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await locating.Received(1).LocateAsync("Save", LocateCare.Act, false, Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task Two_save_lines_go_to_the_locator_and_its_pick_is_clicked()
    {
        var first = ReadLine(1, "Save");
        var second = ReadLine(2, "Save") with { Bounds = new ScreenRect(300, 250, 60, 16), Locator = "ReadText:Save#2", Occurrence = 2 };
        var locating = Locating(first, second);
        LocatorFinds(locating, "the save button", second);

        var result = await RunLocatingAsync(locating, "click the save button");

        result.Verdict.ShouldBe(Verdict.Passed);
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task A_type_step_asks_for_the_field_not_the_label()
    {
        var label = ReadLine(1, "Email");
        var field = new UiElement(2, "Edit", "Email", new ScreenRect(110, 130, 200, 24), true, "Edit:Email", null, ElementSource.Vision);
        var locating = Locating(label);
        LocatorFinds(locating, "the email field", field);

        var result = await RunLocatingAsync(locating, "type \"ana\" into the email field");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("typed into field \"Email\" (element 2)");
        await locating.Received(1).LocateAsync("the email field", LocateCare.Act, true, Arg.Any<CancellationToken>());
        await locating.Received(1).TypeAsync(ActionTarget.Element(2), "ana", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_window_with_only_icons_is_not_called_minimized()
    {
        var locating = Locating();
        locating.LocateAsync("the bell icon", LocateCare.MustMatch, false, Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "There is no bell.", false));

        var result = await RunLocatingAsync(locating, "expect the bell icon");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldBe("I can't find \"the bell icon\" on this screen. There is no bell.");
    }

    [Fact]
    public async Task A_box_the_locator_drew_on_a_window_without_text_is_clicked()
    {
        var gear = new UiElement(1, "Button", "Settings", new ScreenRect(120, 120, 24, 24), true, "Button:Settings", null, ElementSource.Vision);
        var locating = Locating();
        LocatorFinds(locating, "the settings icon", gear);

        var result = await RunLocatingAsync(locating, "click the settings icon");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("clicked button \"Settings\" (element 1)");
        File.Exists(result.Steps[0].ScreenshotPath).ShouldBeTrue();
    }

    [Fact]
    public async Task An_element_gone_from_a_window_without_text_is_gone()
    {
        var locating = Locating();
        locating.LocateAsync("spinner", LocateCare.MustBeGone, false, Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "No spinner.", false));

        var result = await RunLocatingAsync(locating, "expect no spinner");

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.Done);
    }

    [Fact]
    public async Task A_locator_that_gave_up_makes_the_step_inconclusive()
    {
        var locating = Locating(ReadLine(1, "Save"));
        locating.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "The page is still loading.", true));

        var result = await RunLocatingAsync(locating, "click Save");

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("The AI gave up: The page is still loading.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Classic_mode_still_asks_the_model_for_the_element()
    {
        // The model lists the elements itself (Vision:Reading=ModelList): the adapter can't locate.
        var locating = Substitute.For<ILocatingAdapter>();
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen("Shop - cats", Window, SearchBox, SearchButton));

        var result = await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop", Steps("click the search button"), null, null, null, Ct);

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("clicked button \"Search\" (element 2)");
        await ModelWasAsked(1);
        await locating.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
    }

    [Fact]
    public async Task In_pure_vision_exact_text_is_still_found_in_what_was_read()
    {
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Saved", new ScreenRect(10, 250, 60, 16), 0.9)]);
        var locating = Locating();

        var result = await RunLocatingAsync(locating, "expect \"Saved\"");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("\"Saved\" is shown");
    }

    // The screen adapter gives a line of text read with OCR its text as its value.
    [Fact]
    public async Task In_pure_vision_contains_is_checked_on_a_line_of_text()
    {
        var total = ReadLine(1, "Total: 42 lei") with { Value = "Total: 42 lei" };
        var locating = Locating(total);
        LocatorAnswers(locating, "the total", total);

        var result = await RunLocatingAsync(locating, "expect the total contains \"42\"");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.Done);
        step.Message.ShouldContain("contains \"42\"");
    }

    [Fact]
    public async Task In_pure_vision_a_late_icon_is_found_on_a_later_read()
    {
        // The text read stays the same; only the picture gets the bell.
        var bell = new UiElement(2, "Button", "Bell", new ScreenRect(300, 120, 20, 20), true, "Button:Bell", null, ElementSource.Vision);
        var locating = Locating(ReadLine(1, "Inbox"));
        LocatorAnswers(locating, "the bell icon", null, bell);

        var result = await RunLocatingAsync(locating, TimeSpan.FromSeconds(1), null, "expect the bell icon");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("button \"Bell\" is shown");
        await locating.Received(2).LocateAsync("the bell icon", LocateCare.MustMatch, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task In_pure_vision_an_icon_that_goes_away_without_text_changing_is_gone()
    {
        var spinner = new UiElement(2, "Image", "Spinner", new ScreenRect(300, 120, 20, 20), true, "Image:Spinner", null, ElementSource.Vision);
        var locating = Locating(ReadLine(1, "Loading"));
        LocatorAnswers(locating, "spinner", spinner, null);

        var result = await RunLocatingAsync(locating, TimeSpan.FromSeconds(1), null, "expect no spinner");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.Done);
        step.Message.ShouldBe("VERA sees no spinner on this screen");
    }

    [Fact]
    public async Task A_risky_click_on_a_drawn_box_works_after_approval()
    {
        // The approval reads the window again, and a box the model drew isn't in the reading of a changed picture: the locator is asked again.
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 20, 20), true, "Button:Delete", null, ElementSource.Vision);
        var locating = Locating();
        LocatorFinds(locating, "the delete icon", bin);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the delete icon");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("clicked button \"Delete\" (element 1)");
        await locating.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await locating.Received(2).LocateAsync("the delete icon", LocateCare.Act, false, Arg.Any<CancellationToken>());
        locating.DidNotReceiveWithAnyArgs().Remember(default!, default, default);
    }

    // Asked again after the approval, the model may point at something else: VERA does only what was approved.
    [Fact]
    public async Task A_risky_click_does_nothing_when_the_model_finds_something_else_after_approval()
    {
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 20, 20), true, "Button:Delete", null, ElementSource.Vision);
        var other = new UiElement(1, "Button", "Delete account", new ScreenRect(300, 200, 80, 20), true, "Button:Delete account", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the delete icon", bin, other);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the delete icon");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("What VERA found changed after the question (now button \"Delete account\"), so it did nothing.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Asked again, the model may write the same name another way: "Delete" and "delete " are the same button, a link called "Delete" elsewhere is not.
    // A box it draws on the same place is the same thing, however it names it this time: a blinking cursor is enough for it to be asked again.
    [Theory]
    [InlineData("Button", "delete ", 0, true)]
    [InlineData("Image", "Trash can", 3, true)]
    [InlineData("Hyperlink", "Delete", 0, true)]
    [InlineData("Hyperlink", "Delete", 60, false)]
    [InlineData("Button", "Delete", 60, true)]
    public async Task A_risky_click_goes_on_when_the_model_names_the_same_thing_another_way(string role, string name, int moved, bool clicked)
    {
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 40, 20), true, "Button:Delete", null, ElementSource.Vision);
        var again = bin with { Role = role, Name = name, Bounds = bin.Bounds with { X = bin.Bounds.X + moved, Width = bin.Bounds.Width - (moved == 3 ? 4 : 0) } };
        var locating = Locating();
        LocatorAnswers(locating, "the delete icon", bin, again);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the delete icon");

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(clicked ? StepOutcome.Done : StepOutcome.NotDone);
        await locating.Received(clicked ? 1 : 0).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // The click goes where it was approved: a line read on the same place, narrowed to words outside the approved box, is not clicked.
    [Fact]
    public async Task A_risky_click_does_nothing_when_narrowing_moves_it_outside_the_approved_box()
    {
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 40, 20), true, "Button:Delete", null, ElementSource.Vision);
        var line = new UiElement(1, VisionRoles.ReadText, "Delete all files here", new ScreenRect(270, 120, 100, 20), true, "vision:ReadText:Delete all files here", "Delete all files here", ElementSource.Vision);
        var word = line with { Name = "Delete", Value = "Delete", Bounds = new ScreenRect(270, 120, 30, 20) };
        var locating = Locating();
        LocatorAnswers(locating, "the delete icon", bin, line);
        locating.Narrow(line, "the delete icon").Returns(word);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the delete icon");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("button \"Delete\" isn't there any more after the question, so VERA did nothing.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Narrowing that stays inside the approved box is fine.
    [Fact]
    public async Task A_risky_click_narrowed_inside_the_approved_box_is_clicked()
    {
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 40, 20), true, "Button:Delete", null, ElementSource.Vision);
        var line = new UiElement(1, VisionRoles.ReadText, "Delete all", new ScreenRect(290, 120, 60, 20), true, "vision:ReadText:Delete all", "Delete all", ElementSource.Vision);
        var word = line with { Id = 2, Name = "Delete", Value = "Delete", Bounds = new ScreenRect(300, 120, 30, 20) };
        var locating = Locating();
        LocatorAnswers(locating, "the delete icon", bin, line);
        locating.Narrow(line, "the delete icon").Returns(word);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the delete icon");

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.Done);
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // The message says what the tester approved and how the model reads the same place now.
    [Fact]
    public async Task A_risky_click_on_the_same_place_reports_the_approved_element()
    {
        var bin = new UiElement(1, "Button", "Delete", new ScreenRect(300, 120, 40, 20), true, "Button:Delete", null, ElementSource.Vision);
        var again = bin with { Role = "Image", Name = "Trash can" };
        var locating = Locating();
        LocatorAnswers(locating, "the delete icon", bin, again);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the delete icon");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("clicked button \"Delete\" (read again as image \"Trash can\") (element 1)");
    }

    // Alexia's Mac test: "Send" was approved, and asked again the model called the box on the same place "Delete account". That was never approved.
    [Fact]
    public async Task A_risky_click_does_nothing_when_the_same_place_is_read_again_as_another_risky_thing()
    {
        var send = new UiElement(1, "Button", "Send", new ScreenRect(300, 120, 40, 20), true, "Button:Send", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the send button", send, send with { Name = "Delete account" });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the send button");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("button \"Send\" is now read as button \"Delete account\", so VERA did nothing.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Another name that isn't risky is the same box in other words: it is clicked, and the message names both.
    [Fact]
    public async Task A_risky_click_goes_on_when_the_same_place_is_read_again_as_something_harmless()
    {
        var send = new UiElement(1, "Button", "Send", new ScreenRect(300, 120, 40, 20), true, "Button:Send", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the send button", send, send with { Role = "Image", Name = "Paper plane" });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the send button");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.Done);
        step.Message.ShouldBe("clicked button \"Send\" (read again as image \"Paper plane\") (element 1)");
        await locating.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_risky_double_click_does_nothing_when_the_same_place_is_read_again_as_another_risky_thing()
    {
        var send = new UiElement(1, "Button", "Send", new ScreenRect(300, 120, 40, 20), true, "Button:Send", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the send button", send, send with { Name = "Delete account" });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "double click the send button");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("button \"Send\" is now read as button \"Delete account\", so VERA did nothing.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task A_risky_double_click_on_the_same_place_reports_both_names()
    {
        var send = new UiElement(1, "Button", "Send", new ScreenRect(300, 120, 40, 20), true, "Button:Send", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the send button", send, send with { Role = "Image", Name = "Paper plane" });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "double click the send button");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("double-clicked button \"Send\" (read again as image \"Paper plane\") (element 1)");
        await locating.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.DoubleClick, Arg.Any<CancellationToken>());
    }

    // A risky drop is asked about, then both ends are found again: either one read again as another risky thing stops the drag.
    [Theory]
    [InlineData(true, "image \"Report\" is now read as button \"Pay now\", so VERA did nothing.")]
    [InlineData(false, "button \"Delete\" is now read as button \"Delete account\", so VERA did nothing.")]
    public async Task A_risky_drag_does_nothing_when_an_end_is_read_again_as_another_risky_thing(bool draggedRenamed, string message)
    {
        var file = new UiElement(1, "Image", "Report", new ScreenRect(150, 150, 30, 30), true, "Image:Report", null, ElementSource.Vision);
        var bin = new UiElement(2, "Button", "Delete", new ScreenRect(400, 300, 30, 30), true, "Button:Delete", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the report icon", file, draggedRenamed ? file with { Role = "Button", Name = "Pay now" } : file);
        LocatorAnswers(locating, "the delete area", bin, draggedRenamed ? bin : bin with { Name = "Delete account" });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "drag the report icon to the delete area");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe(message);
        await locating.DidNotReceiveWithAnyArgs().DragAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_risky_drag_on_the_same_places_reports_both_names()
    {
        var file = new UiElement(1, "Image", "Report", new ScreenRect(150, 150, 30, 30), true, "Image:Report", null, ElementSource.Vision);
        var bin = new UiElement(2, "Button", "Delete", new ScreenRect(400, 300, 30, 30), true, "Button:Delete", null, ElementSource.Vision);
        var locating = Locating();
        LocatorAnswers(locating, "the report icon", file, file with { Name = "Document" });
        LocatorAnswers(locating, "the delete area", bin, bin with { Role = "Image", Name = "Trash can" });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "drag the report icon to the delete area");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe(
            "dragged image \"Report\" (read again as image \"Document\") (element 1) to button \"Delete\" (read again as image \"Trash can\") (element 2)");
        await locating.Received(1).DragAsync(ActionTarget.Element(1), ActionTarget.Element(2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_drag_to_a_drawn_box_works()
    {
        // The bin shows up on a later reading, which no longer has the file the model drew a box for.
        var file = new UiElement(1, "Image", "File", new ScreenRect(150, 150, 30, 30), true, "Image:File", null, ElementSource.Vision);
        var bin = new UiElement(2, "Button", "Bin", new ScreenRect(400, 300, 30, 30), true, "Button:Bin", null, ElementSource.Vision);
        var locating = Locating();
        LocatorFinds(locating, "the file icon", file);
        LocatorAnswers(locating, "the bin icon", null, bin);

        var result = await RunLocatingAsync(locating, TimeSpan.FromSeconds(1), null, "drag the file icon to the bin icon");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("dragged image \"File\" (element 1) to button \"Bin\" (element 2)");
        await locating.Received(2).LocateAsync("the file icon", LocateCare.Act, false, Arg.Any<CancellationToken>());
        await locating.Received(1).DragAsync(ActionTarget.Element(1), ActionTarget.Element(2), Arg.Any<CancellationToken>());
        locating.DidNotReceiveWithAnyArgs().Remember(default!, default, default);
    }

    [Fact]
    public async Task A_located_element_missing_from_the_reading_is_not_acted_on()
    {
        var gear = new UiElement(7, "Button", "Settings", new ScreenRect(120, 120, 24, 24), true, "Button:Settings", null, ElementSource.Vision);
        var locating = Locating();
        locating.LocateAsync("the settings icon", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(gear, "Found it", false));

        var result = await RunLocatingAsync(locating, "click the settings icon");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("I can't find \"the settings icon\" on this screen. VERA lost the element it found. Try again.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task A_drawn_menu_item_gone_after_approval_is_not_clicked()
    {
        // The question took the app out of front, so its menu closed: asked again, the model says the item isn't there.
        var menu = new UiElement(1, "Button", "Menu", new ScreenRect(120, 120, 20, 20), true, "Button:Menu", null, ElementSource.Vision);
        var item = new UiElement(2, "MenuItem", "Delete all", new ScreenRect(120, 150, 80, 20), true, "MenuItem:Delete all", null, ElementSource.Vision);
        var locating = Locating();
        LocatorFinds(locating, "the menu icon", menu);
        LocatorAnswers(locating, "delete all", item, null);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the menu icon", "click delete all");

        result.Steps[1].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[1].Message.ShouldBe("menu \"Delete all\" isn't there any more after the question, so VERA did nothing.");
        await locating.DidNotReceive().ClickAsync(ActionTarget.Element(2), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());

        // What opened the menu, asked for again on the changed picture, is clicked once more to open it.
        await locating.Received(2).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        locating.DidNotReceiveWithAnyArgs().Remember(default!, default, default);
    }

    [Fact]
    public async Task A_drawn_menu_item_is_clicked_after_its_menu_is_opened_again()
    {
        var menu = new UiElement(1, "Button", "Menu", new ScreenRect(120, 120, 20, 20), true, "Button:Menu", null, ElementSource.Vision);
        var item = new UiElement(2, "MenuItem", "Delete all", new ScreenRect(120, 150, 80, 20), true, "MenuItem:Delete all", null, ElementSource.Vision);
        var locating = Locating();
        LocatorFinds(locating, "the menu icon", menu);
        LocatorAnswers(locating, "delete all", item, null, item);

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => Task.FromResult(true), "click the menu icon", "click delete all");

        result.Steps[1].Message.ShouldBe("clicked menu \"Delete all\" (element 2)");
        await locating.Received(2).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_located_element_missing_from_the_reading_doesnt_pass_a_check_that_its_gone()
    {
        var spinner = new UiElement(7, "Image", "Spinner", new ScreenRect(300, 120, 20, 20), true, "Image:Spinner", null, ElementSource.Vision);
        var locating = Locating();
        locating.LocateAsync("spinner", LocateCare.MustBeGone, false, Arg.Any<CancellationToken>())
            .Returns(new LocateResult(spinner, "Still spinning", false));

        var result = await RunLocatingAsync(locating, "expect no spinner");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe(ElementFinder.LostReason);
    }

    // The model picked the placeholder as the field: its box is only the placeholder's text, so a longer secret typed there would show past it.
    [Fact]
    public async Task A_secret_typed_into_a_field_found_by_its_placeholder_is_covered_across_the_row()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("a-very-long-secret-value");
        var placeholder = ReadLine(1, "Password");
        var field = new UiElement(2, "Edit", "Password", placeholder.Bounds, true, "vision:Edit:Password", null, ElementSource.Vision);
        var locating = Locating(placeholder);
        LocatorFinds(locating, "the password field", field);
        var trail = new SecretTrail();

        var result = await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, trail: trail, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop", Steps("type \"{{secret:pw}}\" into the password field"), null, null, null, Ct);

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.Done);
        var covered = trail.FieldsInWindow(1234).ShouldHaveSingleItem();

        // The line is at (10, 40) in the window, 60 x 16; the window is 400 wide.
        covered.X.ShouldBeLessThanOrEqualTo(10);
        (covered.X + covered.Width).ShouldBeGreaterThanOrEqualTo(380);
        covered.Y.ShouldBeLessThan(40);
        (covered.Y + covered.Height).ShouldBeGreaterThan(56);

        // The click still goes to the field the model chose.
        await locating.Received(1).TypeAsync(ActionTarget.Element(2), "a-very-long-secret-value", Arg.Any<CancellationToken>());
    }

    // The row is covered a little to the left of the placeholder and to the right as far as a long secret goes (three times the placeholder, at least 320 pixels),
    // but no further than the window: a button further along the row stays in sight for the rest of the run.
    [Theory]
    [InlineData(10, 20, 2, 348)] // short: 320 pixels past the placeholder
    [InlineData(10, 60, 2, 388)] // 320 pixels past it, still in the 400-wide window
    [InlineData(10, 120, 2, 398)] // long: three times as far as it is long, but no further than the window's edge
    [InlineData(4, 20, 0, 344)] // near the window's left edge
    public async Task A_secret_typed_into_a_field_found_by_its_placeholder_covers_the_row_up_to_a_point(int x, int width, int left, int coverWidth)
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("a-very-long-secret-value");
        var placeholder = ReadLine(1, "Password") with { Bounds = new ScreenRect(100 + x, 140, width, 16) };
        var field = new UiElement(2, "Edit", "Password", placeholder.Bounds, true, "vision:Edit:Password", null, ElementSource.Vision);
        var locating = Locating(placeholder);
        LocatorFinds(locating, "the password field", field);
        var trail = new SecretTrail();

        await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, trail: trail, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop", Steps("type \"{{secret:pw}}\" into the password field"), null, null, null, Ct);

        // The line is 16 high at y 40 in the window: a quarter line more above and below.
        trail.FieldsInWindow(1234).ShouldBe([new ScreenRect(left, 36, coverWidth, 24)]);
    }

    // A box the model drew around the field is the field: it is covered as it is.
    [Fact]
    public async Task A_secret_typed_into_a_drawn_field_covers_that_field()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        var field = new UiElement(2, "Edit", "Password", new ScreenRect(110, 200, 200, 24), true, "vision:Edit:Password", null, ElementSource.Vision);
        var locating = Locating(ReadLine(1, "Password"));
        LocatorFinds(locating, "the password field", field);
        var trail = new SecretTrail();

        await new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, trail: trail, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop", Steps("type \"{{secret:pw}}\" into the password field"), null, null, null, Ct);

        trail.FieldsInWindow(1234).ShouldBe([new ScreenRect(10, 100, 200, 24)]);
    }

    // OCR read the menu bar as one line: the step clicks the word it names, not the line's middle ("Selection").
    [Fact]
    public async Task A_click_on_a_word_of_a_line_read_with_ocr_clicks_that_word()
    {
        var bar = ReadLine(1, "File Edit Selection View");
        var file = bar with { Id = 9, Name = "File", Bounds = bar.Bounds with { Width = 12 } };
        var locating = Locating(bar);
        LocatorFinds(locating, "File", bar);
        locating.Narrow(bar, "File").Returns(file);

        var result = await RunLocatingAsync(locating, "click File");

        result.Steps.ShouldHaveSingleItem().Message.ShouldBe("clicked text \"File\" (element 9)");
        await locating.Received(1).ClickAsync(ActionTarget.Element(9), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // Read with OCR, a menu's items are lines of text, not MenuItems: the question closes the menu, so what opened it is done once more.
    [Fact]
    public async Task A_risky_menu_line_read_with_ocr_is_clicked_after_its_menu_is_opened_again()
    {
        var file = ReadLine(1, "report.txt");
        var delete = ReadLine(2, "Delete");
        var open = false;
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        ScreenState Read() => Screen("Files", open ? [Window, file, delete] : [Window, file]);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => Read());
        locating.Latest.Returns(_ => Read());
        locating.LocateAsync("the file", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new LocateResult(file, "The file", false));
        locating.LocateAsync("Delete", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => open ? new LocateResult(delete, "In the menu", false) : new LocateResult(null, "No menu", false));
        locating.ClickAsync(ActionTarget.Element(1), ClickKind.Right, Arg.Any<CancellationToken>()).Returns(_ => { open = true; return Task.CompletedTask; });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => { open = false; return Task.FromResult(true); }, "right click the file", "click Delete");

        result.Steps[1].Message.ShouldBe("clicked text \"Delete\" (element 2)");
        await locating.Received(2).ClickAsync(ActionTarget.Element(1), ClickKind.Right, Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // Read with OCR, a line gone after the question may have been on the page, not in a menu: a left click is not done twice (e.g. two of a thing in a cart).
    [Fact]
    public async Task A_risky_line_read_with_ocr_gone_after_the_question_does_not_repeat_a_left_click()
    {
        var item = ReadLine(1, "Blue mug");
        var delete = ReadLine(2, "Delete");
        var shown = false;
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        ScreenState Read() => Screen("Shop", shown ? [Window, item, delete] : [Window, item]);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => Read());
        locating.Latest.Returns(_ => Read());
        locating.LocateAsync("Blue mug", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new LocateResult(item, "The mug", false));
        locating.LocateAsync("Delete", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => shown ? new LocateResult(delete, "On the page", false) : new LocateResult(null, "Not there", false));
        locating.ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>()).Returns(_ => { shown = true; return Task.CompletedTask; });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => { shown = false; return Task.FromResult(true); }, "click Blue mug", "click Delete");

        result.Steps[1].Outcome.ShouldNotBe(StepOutcome.Done);
        result.Steps[1].Message.ShouldContain("isn't there any more after the question");
        await locating.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await locating.DidNotReceive().ClickAsync(ActionTarget.Element(2), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    // A hover opens a menu too: it is done once more.
    [Fact]
    public async Task A_risky_menu_line_read_with_ocr_is_clicked_after_hovering_again()
    {
        var file = ReadLine(1, "Edit");
        var delete = ReadLine(2, "Delete");
        var open = false;
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        ScreenState Read() => Screen("Files", open ? [Window, file, delete] : [Window, file]);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => Read());
        locating.Latest.Returns(_ => Read());
        locating.LocateAsync("Edit", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(new LocateResult(file, "The menu", false));
        locating.LocateAsync("Delete", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(_ => open ? new LocateResult(delete, "In the menu", false) : new LocateResult(null, "No menu", false));
        locating.HoverAsync(ActionTarget.Element(1), Arg.Any<CancellationToken>()).Returns(_ => { open = true; return Task.CompletedTask; });

        var result = await RunLocatingAsync(locating, TimeSpan.Zero, _ => { open = false; return Task.FromResult(true); }, "hover over Edit", "click Delete");

        result.Steps[1].Message.ShouldBe("clicked text \"Delete\" (element 2)");
        await locating.Received(2).HoverAsync(ActionTarget.Element(1), Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // Read with OCR the pictures are compared to settle, and an animation never stops: the step goes on after a few readings, not after the whole wait.
    [Fact]
    public async Task A_picture_that_never_settles_is_not_waited_for_the_whole_wait()
    {
        var reads = 0;
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => Spinning(reads++));
        locating.Latest.Returns(_ => Spinning(reads));
        locating.LocateAsync("spinner", LocateCare.MustBeGone, false, Arg.Any<CancellationToken>()).Returns(new LocateResult(null, "No spinner.", false));

        var result = await RunLocatingAsync(locating, TimeSpan.FromSeconds(2), null, "expect no spinner");

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.Done);
        reads.ShouldBeLessThanOrEqualTo(5);

        // A big square in another place on every reading.
        static ScreenState Spinning(int frame)
        {
            using var bitmap = new SKBitmap(400, 300);
            bitmap.Erase(SKColors.White);
            using (var canvas = new SKCanvas(bitmap))
            using (var paint = new SKPaint { Color = SKColors.Black })
            {
                canvas.DrawRect(SKRect.Create((frame % 4) * 100, 0, 100, 300), paint);
            }

            using var image = SKImage.FromBitmap(bitmap);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            return new ScreenState("Shop - cats", [Window], png.ToArray(), []);
        }
    }

    [Fact]
    public async Task Expect_contains_reads_the_text_inside_a_box_from_the_picture()
    {
        var locating = DocumentWithText(("File", 10), ("hello", 60));

        var result = await RunLocatingAsync(locating, "expect the Document contains \"hello\"");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.Done);
        step.Message.ShouldBe("text area \"Document\" contains \"hello\"");
    }

    [Fact]
    public async Task Expect_contains_fails_when_the_text_is_outside_the_box()
    {
        var locating = DocumentWithText(("hello", 10), ("world", 60));

        var result = await RunLocatingAsync(locating, "expect the Document contains \"hello\"");

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.CheckFailed);
    }

    [Fact]
    public async Task A_window_with_a_password_never_shows_what_was_read()
    {
        var locating = DocumentWithText(("Password", 60), ("hunter2", 90));

        var result = await RunLocatingAsync(locating, "expect the Document contains \"hello\"");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldBe("text area \"Document\" doesn't contain \"hello\".");
        step.Message.ShouldNotContain("hunter2");
    }

    [Theory]
    [InlineData("hello", StepOutcome.CheckFailed, "\"the second line\" doesn't contain \"hello\".")]
    [InlineData("hunt", StepOutcome.Done, "\"the second line\" contains \"hunt\"")]
    public async Task A_line_read_in_a_window_with_a_password_is_named_by_the_step_s_words(string text, StepOutcome outcome, string message)
    {
        var locating = DocumentWithText(("Password", 60), ("hunter2", 90));
        LocatorFinds(locating, "the second line", ReadLine(2, "hunter2") with { Value = "hunter2" });

        var result = await RunLocatingAsync(locating, $"expect the second line contains \"{text}\"");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(outcome);
        step.Message.ShouldBe(message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Blank_text_is_never_found_in_text_read_off_the_picture(string text)
    {
        var locating = DocumentWithText(("hello", 60));

        var result = await RunLocatingAsync(locating, $"expect the Document contains \"{text}\"");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("The text to look for is blank, so VERA can't check it on the picture.");
    }

    // A text area the model drew under the top 40 pixels, with no value of its own, and the lines read at these heights of the picture.
    private ILocatingAdapter DocumentWithText(params (string Text, int Y)[] lines)
    {
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns([.. lines.Select(l => new ScreenText(l.Text, new ScreenRect(10, l.Y, 80, 16), 0.9))]);
        var locating = Locating();
        LocatorFinds(locating, "the Document", new UiElement(2, "Document", "Document", new ScreenRect(100, 140, 400, 260), true, "Document:Document", null, ElementSource.Vision));
        return locating;
    }

    // A window read with OCR: its lines of text are the elements, and the locator is asked where things are.
    // Two buttons with the same words, read off a picture that shows them in these colours: the boxes the model draws around them are 3 and 4.
    private (ILocatingAdapter Locating, UiElement First, UiElement Second) TwoContinues(string first, string second)
    {
        ScreenRect[] words = [new(120, 120, 60, 16), new(120, 220, 60, 16)];
        using var bitmap = new SKBitmap(400, 300);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColor.Parse("#efefef"));
            foreach (var (at, color) in words.Zip([first, second]))
            {
                using var ink = new SKPaint { Color = SKColor.Parse(color) };
                for (var x = 0; x < at.Width; x += 6)
                {
                    canvas.DrawRect(at.X - Window.Bounds.X + x, at.Y - Window.Bounds.Y + 2, 1, 12, ink);
                }
            }
        }

        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var locating = Locating([.. words.Select((at, i) => Drawn(i + 1, VisionRoles.ReadText, "Continue", at))]);
        var screen = locating.Latest! with { ScreenshotPng = png.ToArray() };
        var latest = screen;
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => latest = screen);
        locating.Latest.Returns(_ => latest);
        _locatedInto = found => latest = latest.Elements.Contains(found) ? latest : latest with { Elements = [.. latest.Elements, found] };
        return (locating, Box(3, words[0]), Box(4, words[1]));

        static UiElement Box(int id, ScreenRect at) => Drawn(id, "Button", "Continue", new ScreenRect(at.X - 12, at.Y - 7, at.Width + 24, at.Height + 14));
    }

    private ILocatingAdapter Locating(params UiElement[] lines)
    {
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var screen = new ScreenState("Shop - cats", [Window, .. lines], png.ToArray(), []);
        var latest = screen;
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => latest = screen);
        locating.Latest.Returns(_ => latest);
        locating.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "Not there.", false));
        locating.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "Not there.", false));
        _locatedInto = found => latest = latest.Elements.Contains(found) ? latest : latest with { Elements = [.. latest.Elements, found] };
        return locating;
    }

    private Action<UiElement> _locatedInto = _ => { };

    // The hint of every question to the locator, in turn.
    private static List<LocateHint?> HintsFor(ILocatingAdapter locating)
    {
        var hints = new List<LocateHint?>();
        locating.When(l => l.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()))
            .Do(call => hints.Add(call.ArgAt<LocateHint?>(3)));
        return hints;
    }

    // The locator finds the element; a box it drew is added to the latest reading, as ScreenAdapter does.
    private void LocatorFinds(ILocatingAdapter locating, string what, UiElement found)
    {
        var into = _locatedInto;
        LocateResult Find()
        {
            into(found);
            return new LocateResult(found, "Found it", false);
        }

        locating.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => Find());
        locating.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()).Returns(_ => Find());
    }

    private static UiElement ReadLine(int id, string text) =>
        new(id, VisionRoles.ReadText, text, new ScreenRect(110, 110 + (id * 30), 60, 16), true, $"ReadText:{text}", null, ElementSource.Vision);

    // It fills most of the window, its middle too.
    private static readonly UiElement EditorPage = new(2, "Document", "Text editor", new ScreenRect(100, 140, 400, 250), true, "page", "");

    // A chat: what was said, and under it the box to write in.
    private static readonly UiElement Messages = new(1, "List", "Messages", new ScreenRect(100, 140, 400, 200), true, "messages", "");
    private static readonly UiElement MessageBox = new(2, "Edit", "Type a message", new ScreenRect(110, 360, 380, 30), true, "message", "");

    private StepRunner NewKnowingRunner(IAppAdapter adapter, TimeSpan? wait = null) =>
        new(_ => adapter, _llm, _secrets, _output, TimeSpan.Zero, wait ?? TimeSpan.Zero, textReader: _reader, knowledge: UiKnowledge.Default);

    // For a model elsewhere, with "everything typed" ticked: the saved picture is covered as the model's.
    private StepRunner NewCoveringRunner(IAppAdapter adapter) =>
        new(_ => adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, textReader: _reader, hideWords: [], mode: InteractionMode.Vision,
            privacy: new PrivacyChoice { Kinds = CoverKinds.Typed }, knowledge: UiKnowledge.Default);

    private Task<StepRunResult> RunKnowingAsync(string? app, params string[] lines) =>
        NewKnowingRunner(_adapter)
            .RunAsync(1234, "Shop", Steps(lines), null, null, null, Ct, appName: app);

    private Task<StepRunResult> RunLocatingAsync(ILocatingAdapter locating, params string[] lines) => RunLocatingAsync(locating, TimeSpan.Zero, null, lines);

    private Task<StepRunResult> RunLocatingAsync(ILocatingAdapter locating, TimeSpan wait, Func<string, Task<bool>>? approveRisky, params string[] lines) =>
        new StepRunner(_ => locating, _llm, _secrets, _output, TimeSpan.Zero, wait, mode: InteractionMode.Vision, textReader: _reader)
            .RunAsync(1234, "Shop", Steps(lines), approveRisky, null, null, Ct);

    // The locator answers in turn, one answer per question, the last one from then on; a box it finds is added to the latest reading.
    private void LocatorAnswers(ILocatingAdapter locating, string what, params UiElement?[] answers)
    {
        var into = _locatedInto;
        var asked = 0;
        LocateResult Next()
        {
            var found = answers[Math.Min(asked++, answers.Length - 1)];
            if (found is null)
            {
                return new LocateResult(null, "Not there.", false);
            }

            into(found);
            return new LocateResult(found, "Found it", false);
        }

        locating.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => Next());
        locating.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()).Returns(_ => Next());
    }

    // The locator finds the element once, and gives up when asked again.
    private void LocatorGivesUpAfter(ILocatingAdapter locating, string what, UiElement found)
    {
        LocatorAnswers(locating, what, found);
        var asked = 0;
        var into = _locatedInto;
        locating.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            into(found);
            return asked++ == 0 ? new LocateResult(found, "Found it", false) : new LocateResult(null, "Too blurry", true);
        });
    }

    private Task<StepRunResult> RunAsync(params string[] lines) => RunAsync(lines, null);

    private Task<StepRunResult> RunAsync(string[] lines, Func<string, Task<bool>>? approveRisky) =>
        NewRunner().RunAsync(1234, "Shop", Steps(lines), approveRisky, null, null, Ct);

    // Waits up to 0.5 s, reading every 50 ms.
    private Task<StepRunResult> RunWaitingAsync(string line) =>
        NewRunner(TimeSpan.FromMilliseconds(500)).RunAsync(1234, "Shop", Steps(line), null, null, null, Ct);

    // Each reading shows the next screen; the last one stays.
    private void ScreensShow(params ScreenState[] screens) =>
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(screens[0], screens[1..]);

    private static ScreenState Screen(string title, params UiElement[] elements) => new(title, elements, ReadOnlyMemory<byte>.Empty, []);

    private Task<AgentAction> ModelWasAsked(int times) =>
        _llm.Received(times).DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());

    // "More" (5) opens a menu with "Delete Note" (6).
    private void MenuOpens(Func<bool> isOpen, Action<bool> open)
    {
        var more = new UiElement(5, "SplitButton", "More", new ScreenRect(400, 110, 20, 20), true, "more");
        var item = new UiElement(6, "MenuItem", "Delete Note", new ScreenRect(400, 200, 80, 20), true, "deleteNote");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => isOpen() ? Screen("Notes", Window, more, item) : Screen("Notes", Window, more));
        _adapter.ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>()).Returns(_ => { open(true); return Task.CompletedTask; });
        ModelPoints("the more button", 5);
        ModelPoints("the delete note", 6);
    }

    private void ModelPointsWhenShown(string description, UiElement element) =>
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == $"Click {description}"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<ScreenState>(1).Elements.Contains(element)
                ? new AgentAction(AgentActionType.Click, ActionTarget.Element(element.Id), null, "Found it")
                : new AgentAction(AgentActionType.Fail, null, null, "Gone"));

    // The text reader sees one line near the bottom of the window; it becomes element 5, after the four elements.
    private void ScreenHasText(string text)
    {
        _reader = Substitute.For<ITextReader>();
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText(text, new ScreenRect(10, 250, 200, 16), 0.9)]);
    }

    private static UiElement Seen(int id, string role, string name) =>
        new(id, role, name, new ScreenRect(110 + (id * 20), 110, 18, 20), true, $"vision:{role}:{name}", role == "Edit" ? "" : null, ElementSource.Vision);

    private static UiElement TextLine(string text, int width = 200) =>
        new(5, TextLines.Role, text, new ScreenRect(110, 350, width, 16), true, $"Text:{text}", text, ElementSource.Vision);

    private void ModelPoints(string description, int id) => ModelAnswers(description, new AgentAction(AgentActionType.Click, ActionTarget.Element(id), null, "Found it"));

    // A runner with knowledge puts its advice on the lines after the description.
    private void ModelAnswers(string description, AgentAction action) =>
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == $"Click {description}" || t.Description.StartsWith($"Click {description}\n", StringComparison.Ordinal)), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(action);

    private void ScreenShows(params UiElement[] elements)
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", elements, png.ToArray(), []));
    }

    // A page taller than the window (300), with a toolbar that stays, a link every 50 pixels, two links that can be mixed up, and perhaps the cat.
    private sealed class Page
    {
        private int _offset;

        public Page(int pageHeight, int pixelsPerNotch, int? catAt, IAppAdapter adapter, ILlmClient llm)
        {
            adapter.ScrollAsync(Arg.Is<ActionTarget>(ActionTarget.Element(0)), Arg.Any<int>(), Arg.Is(0), Arg.Any<CancellationToken>()).Returns(call =>
            {
                Notches.Add(call.ArgAt<int>(1));
                _offset = Math.Clamp(_offset + (call.ArgAt<int>(1) * pixelsPerNotch), 0, pageHeight - Window.Bounds.Height);
                return Task.CompletedTask;
            });
            adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                List<UiElement> elements = [Window, Link(1, "Toolbar", 0)];
                for (var y = 0; y < pageHeight; y += 50)
                {
                    Add(elements, y % 200 == 0 ? "edit" : $"Link {y}", y - _offset);
                }

                if (catAt is { } at)
                {
                    Add(elements, "Orange cat", at - _offset);
                }

                return new ScreenState("Shop - cats", elements, ReadOnlyMemory<byte>.Empty, []);
            });
            llm.DecideNextActionAsync(
                    Arg.Is<TestTask>(t => t.Description == "Click the orange cat"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
                .Returns(call => call.ArgAt<ScreenState>(1).Elements.FirstOrDefault(e => e.Name == "Orange cat") is { } cat
                    ? new AgentAction(AgentActionType.Click, ActionTarget.Element(cat.Id), null, "Found it")
                    : new AgentAction(AgentActionType.Fail, null, null, "No cat"));
        }

        public List<int> Notches { get; } = [];

        public int Scrolls => Notches.Count;

        private static void Add(List<UiElement> elements, string name, int y)
        {
            if (y is >= 0 and < 300)
            {
                elements.Add(Link(elements.Count, name, y));
            }
        }

        private static UiElement Link(int id, string name, int y) =>
            new(id, "Hyperlink", name, new ScreenRect(110, 100 + y, 200, 20), true, $"Hyperlink:{name}");
    }

    private sealed class ListProgress<T> : IProgress<T>
    {
        public List<T> Items { get; } = [];

        public void Report(T value) => Items.Add(value);
    }
}
