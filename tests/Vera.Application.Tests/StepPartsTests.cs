using SkiaSharp;

using Vera.Core;
using Vera.Input;
using Vera.Knowledge;
using Vera.Llm;
using Vera.Replay;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>What the tester sees inside a step: which page, what was found, what was done and whether a check held.</summary>
public sealed class StepPartsTests : IDisposable
{
    private static readonly UiElement Window = new(0, "Window", "Shop", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement SearchBox = new(1, "Edit", "Search", new ScreenRect(110, 110, 200, 20), true, "q", "ana@home.ro");
    private static readonly UiElement SearchButton = new(2, "Button", "Search", new ScreenRect(320, 110, 60, 20), true, "go");
    private static readonly UiElement Results = new(3, "Hyperlink", "Results", new ScreenRect(110, 150, 200, 20), true, "r");
    private static readonly UiElement Delete = new(4, "Button", "Delete account", new ScreenRect(110, 200, 120, 20), true, "del");

    // Long enough for VERA to look again, too short to slow the tests down.
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(100);

    // For what ends before the wait is over.
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(3);

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-parts-tests", Guid.NewGuid().ToString("N"));
    private IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();
    private readonly List<StepActivity> _activities = [];

    public StepPartsTests()
    {
        Shows("Shop", Window, SearchBox, SearchButton, Results, Delete);
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "There is no such element."));
        ModelPoints("the search box", 1);
        ModelPoints("the search button", 2);
        ModelPoints("the results", 3);
        ModelPoints("the delete button", 4);
        ModelPoints("the address bar", 1);
        ModelPoints("the page's search box", 2);
        _secrets.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
    }

    private static readonly string[] ToWikipedia = ["type \"wikipedia.org\" into the address bar", "press enter"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("click the button", "Page Find Do Check")]
    [InlineData("right click the button", "Page Find Do Check")]
    [InlineData("double click the button", "Page Find Do Check")]
    [InlineData("type \"cats\" into the box", "Page Find Do Check")]
    [InlineData("scroll down 3 in the list", "Page Find Do Check")]
    [InlineData("scroll down until the cat", "Page Find Do Check")]
    [InlineData("drag the file to the bin", "Page Find Do Check")]
    [InlineData("scroll down 3 in the page", "Page Do Check")]
    [InlineData("press enter", "Page Do Check")]
    [InlineData("hover over the button", "Page Find Do")]
    [InlineData("expect the button", "Page Find Check")]
    [InlineData("expect \"Saved\"", "Page Find Check")]
    [InlineData("expect no button", "Page Find Check")]
    [InlineData("expect the box contains \"cats\"", "Page Find Check")]
    [InlineData("expect title contains \"cats\"", "Page Check")]
    public void Every_kind_of_step_has_its_parts(string line, string kinds) =>
        string.Join(' ', StepPart.KindsOf(StepParser.Parse(line)!)).ShouldBe(kinds);

    [Fact]
    public async Task The_parts_of_a_click()
    {
        (await PartsAsync("click the search button")).ShouldBe([
            new(StepPartKind.Page, PartState.Done, "Shop"),
            new(StepPartKind.Find, PartState.Done, "button \"Search\""),
            new(StepPartKind.Do, PartState.Done, "clicked"),
            new(StepPartKind.Check, PartState.NotSure, "Nothing changed on the screen")]);
    }

    [Theory]
    [InlineData("right click the results", "right-clicked")]
    [InlineData("double click the results", "double-clicked")]
    [InlineData("type \"cats\" into the search box", "typed")]
    [InlineData("press enter", "pressed enter")]
    [InlineData("scroll down 3 in the page", "scrolled down")]
    [InlineData("scroll up 3 in the results", "scrolled up")]
    [InlineData("scroll down until the results", "no need to scroll")]
    [InlineData("drag the results to the search box", "dragged")]
    [InlineData("hover over the results", "hovered")]
    public async Task What_was_done_is_said_shortly(string line, string did)
    {
        var parts = await PartsAsync(line);

        parts.Single(p => p.Kind == StepPartKind.Do).ShouldBe(new StepPart(StepPartKind.Do, PartState.Done, did));
        parts.Where(p => p.Kind != StepPartKind.Check).ShouldAllBe(p => p.State == PartState.Done);
    }

    [Fact]
    public async Task A_drag_finds_two_things()
    {
        (await PartsAsync("drag the results to the search box"))[1].Text.ShouldBe("link \"Results\" and field \"Search\"");
    }

    [Fact]
    public async Task What_wasnt_found_fails_the_find_part()
    {
        var step = await StepAsync("click the cart");

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("I can't find \"the cart\" on this screen. There is no such element.");
        step.Parts.ShouldBe([
            new(StepPartKind.Page, PartState.Done, "Shop"),
            new(StepPartKind.Find, PartState.Failed, "I can't find \"the cart\" on this screen."),
            new(StepPartKind.Do, PartState.Waiting, ""),
            new(StepPartKind.Check, PartState.Waiting, "")]);
    }

    [Fact]
    public async Task What_isnt_found_by_scrolling_fails_the_find_part()
    {
        var step = await StepAsync("scroll down until the cart");

        step.Parts!.Select(p => p.State).ShouldBe([PartState.Done, PartState.Failed, PartState.Waiting, PartState.Waiting]);
        step.Message.ShouldEndWith("The model's last answer: There is no such element.");
        step.Parts![1].Text.ShouldBe("I can't find \"the cart\", and the window doesn't scroll down.");
        _activities.ShouldContain(a => a.Parts![2].State == PartState.Running && a.Parts[2].Text == "Scrolling…");
    }

    [Fact]
    public async Task A_window_that_cant_be_read_fails_the_page_part()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns<ScreenState>(_ => throw new InvalidOperationException("The app is closed."));

        (await PartsAsync("click the search button")).ShouldBe([
            new(StepPartKind.Page, PartState.Failed, "The app is closed."),
            new(StepPartKind.Find, PartState.Waiting, ""),
            new(StepPartKind.Do, PartState.Waiting, ""),
            new(StepPartKind.Check, PartState.Waiting, "")]);
    }

    [Fact]
    public async Task A_click_that_isnt_approved_fails_the_do_part()
    {
        var parts = await PartsAsync("click the delete button", approveRisky: _ => Task.FromResult(false));

        parts.Select(p => p.State).ShouldBe([PartState.Done, PartState.Done, PartState.Failed, PartState.Waiting]);
        parts[2].Text.ShouldBe("Stopped: clicking button \"Delete account\" wasn't approved.");
    }

    [Theory]
    [InlineData("expect the results", "link \"Results\"")]
    [InlineData("expect \"Results\"", "the text")]
    [InlineData("expect no cart", "not found")]
    [InlineData("expect no \"Cart\"", "not found")]
    [InlineData("expect the search box contains \"ana\"", "field \"Search\"")]
    public async Task The_parts_of_a_check_that_holds(string line, string found)
    {
        var step = await StepAsync(line);

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        step.Parts!.ShouldAllBe(p => p.State == PartState.Done);
        step.Parts![1].Text.ShouldBe(found);
    }

    [Theory]
    [InlineData("expect the cart", PartState.NotSure, "I can't find \"the cart\" on this screen.")]
    [InlineData("expect \"Cart\"", PartState.NotSure, "The text isn't there")]
    [InlineData("expect the cart contains \"1\"", PartState.NotSure, "I can't find \"the cart\" on this screen.")]
    [InlineData("expect no results", PartState.Done, "link \"Results\" is still shown.")]
    [InlineData("expect no \"Results\"", PartState.Done, "The text is still there")]
    public async Task A_check_that_doesnt_hold_fails_the_check_part(string line, PartState find, string check)
    {
        ModelPoints("results", 3);

        var step = await StepAsync(line);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Parts!.Select(p => p.State).ShouldBe([PartState.Done, find, PartState.Failed]);
        step.Parts![2].Text.ShouldBe(check);
    }

    [Fact]
    public async Task A_title_that_doesnt_fit_fails_the_check_part()
    {
        var step = await StepAsync("expect title contains \"cats\"");

        step.Parts.ShouldBe([new(StepPartKind.Page, PartState.Done, "Shop"), new(StepPartKind.Check, PartState.Failed, step.Message)]);
    }

    [Fact]
    public async Task What_a_field_holds_is_in_no_part()
    {
        var step = await StepAsync("expect the search box contains \"dogs\"");

        step.Message.ShouldContain("ana@home.ro");
        step.Parts![2].ShouldBe(new StepPart(StepPartKind.Check, PartState.Failed, "The text isn't there"));
        Told().ShouldNotContain("ana@home.ro");
    }

    // Read as a picture, a field with text in it can be found as that text.
    [Theory]
    [InlineData("expect the search box contains \"ana\"", PartState.Done, "\"the search box\"")]
    [InlineData("expect the search box contains \"dogs\"", PartState.Done, "\"the search box\"")]
    [InlineData("type \"dogs\" into the search box", PartState.Failed, "\"the search box\" can't take text. Describe the field or text area to type into.")]
    public async Task A_field_found_by_its_text_is_named_by_the_steps_words(string line, PartState state, string text)
    {
        Shows("Shop", Window, ReadLine("ana@home.ro"));

        (await PartsAsync(line))[1].ShouldBe(new StepPart(StepPartKind.Find, state, text));

        Told().ShouldNotContain("ana@home.ro");
    }

    // The model names a box by the text it sees in it, so a filled field is called what it holds.
    [Theory]
    [InlineData("click the search box")]
    [InlineData("right click the search box")]
    [InlineData("double click the search box")]
    [InlineData("hover over the search box")]
    [InlineData("scroll down 3 in the search box")]
    [InlineData("scroll down until the search box")]
    [InlineData("type \"dogs\" into the search box")]
    [InlineData("expect the search box")]
    [InlineData("expect the search box contains \"dogs\"")]
    [InlineData("expect no search box")]
    public async Task A_field_drawn_on_the_picture_is_named_by_the_steps_words(string line)
    {
        ModelPoints("search box", 1);
        foreach (var role in new[] { "Edit", "ComboBox", "Document" })
        {
            Shows("Shop", Window, Drawn(1, role, "ana@home.ro"));

            var step = await StepAsync(line);

            step.Message.ShouldContain("ana@home.ro");
            step.Parts![1].ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, line.StartsWith("expect no", StringComparison.Ordinal) ? "\"search box\"" : "\"the search box\""));
        }

        Told().ShouldNotContain("ana@home.ro");
    }

    [Theory]
    [InlineData("click the search box")]
    [InlineData("double click the search box")]
    [InlineData("hover over the search box")]
    [InlineData("expect the search box")]
    public async Task A_line_read_off_the_picture_is_named_by_the_steps_words(string line)
    {
        Shows("Shop", Window, ReadLine("ana@home.ro"));

        var step = await StepAsync(line);

        step.Message.ShouldContain("ana@home.ro");
        step.Parts![1].ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, "\"the search box\""));
        Told().ShouldNotContain("ana@home.ro");
    }

    [Theory]
    [InlineData("Button", "button \"Search\"")]
    [InlineData("Hyperlink", "link \"Search\"")]
    [InlineData("TabItem", "tab \"Search\"")]
    public async Task Another_box_drawn_on_the_picture_keeps_its_name(string role, string named)
    {
        Shows("Shop", Window, SearchBox, Drawn(2, role, "Search"));

        (await PartsAsync("click the search button"))[1].Text.ShouldBe(named);
    }

    [Fact]
    public async Task What_failed_names_each_field_by_its_own_words()
    {
        ModelPoints("the old field", 1);
        ModelPoints("the new field", 2);
        Shows("Shop", Window, Drawn(1, "Edit", "ana@home.ro"), Drawn(2, "Edit", "Delete mia@home.ro"));

        var refused = await StepAsync("drag the old field to the new field", approveRisky: _ => Task.FromResult(false));

        refused.Message.ShouldBe("Stopped: dropping onto field \"Delete mia@home.ro\" wasn't approved.");
        refused.Parts![2].ShouldBe(new StepPart(StepPartKind.Do, PartState.Failed, "Stopped: dropping onto \"the new field\" wasn't approved."));

        Shows("Shop", Window, Drawn(1, "Edit", "ana@home.ro") with { IsEnabled = false });
        (await PartsAsync("click the old field"))[1].Text.ShouldBe("\"the old field\" is disabled.");
        Told().ShouldNotContain("@home.ro");
    }

    // The box on the same place is what was approved, however the model reads it after the question.
    [Fact]
    public async Task What_was_found_keeps_the_name_that_was_approved()
    {
        ModelPoints("the delete icon", 1);
        Shows("Shop", Window, Drawn(1, "Button", "Delete"));

        var step = await StepAsync("click the delete icon", approveRisky: _ =>
        {
            Shows("Shop", Window, Drawn(1, "Image", "Red cross"));
            return Task.FromResult(true);
        });

        step.Message.ShouldBe("clicked button \"Delete\" (read again as image \"Red cross\") (element 1)");
        step.Parts![1].ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, "button \"Delete\""));
    }

    [Fact]
    public async Task A_field_read_again_as_something_else_risky_is_named_by_the_steps_words()
    {
        ModelPoints("the old field", 1);
        Shows("Shop", Window, Drawn(1, "Edit", "Delete ana@home.ro"));

        var step = await StepAsync("click the old field", approveRisky: _ =>
        {
            Shows("Shop", Window, Drawn(1, "Edit", "Delete mia@home.ro"));
            return Task.FromResult(true);
        });

        step.Message.ShouldBe("field \"Delete ana@home.ro\" is now read as field \"Delete mia@home.ro\", so VERA did nothing.");
        step.Parts![2].State.ShouldBe(PartState.Failed);
        Told().ShouldNotContain("@home.ro");
    }

    [Fact]
    public async Task A_field_that_went_away_is_named_by_the_steps_words()
    {
        ModelPoints("the old field", 1);
        Shows("Shop", Window, Drawn(1, "Edit", "Delete ana@home.ro"));

        var step = await StepAsync("click the old field", approveRisky: _ =>
        {
            Shows("Shop", Window, SearchButton);
            return Task.FromResult(true);
        });

        step.Message.ShouldStartWith("field \"Delete ana@home.ro\" isn't there any more");
        step.Parts![2].Text.ShouldStartWith("\"the old field\" isn't there any more");
        Told().ShouldNotContain("ana@home.ro");
    }

    [Theory]
    [InlineData("expect the search box")]
    [InlineData("expect no search box")]
    public async Task A_line_that_may_be_a_password_is_in_no_part(string line)
    {
        ModelPoints("search box", 1);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop", [Window, ReadLine("hunter22")], ReadOnlyMemory<byte>.Empty, [])
        {
            Texts = [new ScreenText("Password", new ScreenRect(110, 90, 80, 16), 0.9)],
        });

        var step = await StepAsync(line);

        step.Message.ShouldContain("hunter22");
        step.Parts![1].State.ShouldBe(PartState.Done);
        Told().ShouldNotContain("hunter22");
    }

    [Fact]
    public async Task Typed_text_is_in_no_part()
    {
        await PartsAsync("type \"red shoes\" into the search box");

        Told().ShouldNotContain("red shoes");
    }

    [Fact]
    public async Task A_typed_secret_is_hidden_in_the_parts()
    {
        _secrets.GetAsync("login", Arg.Any<CancellationToken>()).Returns("hunter22");
        var trail = new SecretTrail();

        await RunAsync(["type \"{{secret:login}}\" into the search box", "click the hunter22 cart"], trail: trail);

        Told().ShouldContain("I can't find \"the *** cart\" on this screen.");
        Told().ShouldNotContain("hunter22");
    }

    // The model may repeat what it saw, also what was typed or what a field holds.
    [Theory]
    [InlineData("click the cart", AgentActionType.Fail, "I can't find \"the cart\" on this screen.")]
    [InlineData("hover over the cart", AgentActionType.Fail, "I can't find \"the cart\" on this screen.")]
    [InlineData("expect the cart", AgentActionType.Fail, "I can't find \"the cart\" on this screen.")]
    [InlineData("expect the cart contains \"1\"", AgentActionType.Fail, "I can't find \"the cart\" on this screen.")]
    [InlineData("scroll down until the cart", AgentActionType.Fail, "I can't find \"the cart\", and the window doesn't scroll down.")]
    [InlineData("click the cart", AgentActionType.GiveUp, "The AI gave up.")]
    [InlineData("click the cart", AgentActionType.Click, "The AI pointed at a spot, not at one of the numbered elements, so VERA can't tell which it is.")]
    public async Task What_the_model_says_is_in_no_part(string line, AgentActionType answer, string text)
    {
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description.StartsWith("Click the cart", StringComparison.Ordinal)), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(answer, null, null, "I only see a search box with red shoes."));

        var step = (await RunAsync(["type \"red shoes\" into the search box", line])).Steps[^1];

        step.Message.ShouldContain("red shoes");
        step.Parts!.Single(p => p.State == PartState.Failed).Text.ShouldBe(text);
        Told().ShouldNotContain("red shoes");
    }

    // The page changes with every reading, so the last answer is about another page.
    [Fact]
    public async Task What_the_model_says_about_the_last_page_is_in_no_part()
    {
        var window = new ChangingWindow(
            reading => (Window.Bounds, [(new string('x', reading), new ScreenRect(10, 60, 80, 16))]),
            (question, _) => question == 1 ? ChangingWindow.Found(Drawn(1, "Edit", "ana@home.ro")) : new(null, "I only see red shoes.", GaveUp: true));
        _adapter = window;

        var step = (await RunAsync(["expect the search box contains \"dogs\""], wait: TimeSpan.FromMilliseconds(200), textReader: window)).Steps.ShouldHaveSingleItem();

        step.Message.ShouldContain("red shoes");
        step.Parts!.Select(p => p.State).ShouldBe([PartState.Done, PartState.Failed, PartState.Waiting]);
        step.Parts![1].Text.ShouldBe("VERA can't tell where \"the search box\" is on the page as it is now.");
        Told().ShouldNotContain("red shoes");
        Told().ShouldNotContain("ana@home.ro");
    }

    [Theory]
    [InlineData("Google Chrome", "https://en.wikipedia.org/wiki/Cat?token=1", "en.wikipedia.org")]
    [InlineData("Google Chrome", null, "shop.ro - Google Chrome")]
    [InlineData("Notepad", "https://en.wikipedia.org/wiki/Cat?token=1", "shop.ro - Google Chrome")]
    public async Task The_page_is_the_site_or_the_title_without_a_full_address(string app, string? address, string shown)
    {
        Shows("https://shop.ro/reset?token=1 - Google Chrome", Window, new UiElement(1, "Document", "Page", new ScreenRect(100, 140, 400, 250), true, "page", address));

        var parts = await PartsAsync("press enter", app: app);

        parts[0].ShouldBe(new StepPart(StepPartKind.Page, PartState.Done, shown));
        Told().ShouldNotContain("token");
    }

    [Fact]
    public async Task A_part_that_runs_is_reported()
    {
        await PartsAsync("click the search button");

        _activities[0].Parts!.Select(p => p.State).ShouldBe([PartState.Running, PartState.Waiting, PartState.Waiting, PartState.Waiting]);
        _activities.ShouldContain(a => a.Phase == StepPhase.Finding
            && a.Parts![0].State == PartState.Done && a.Parts[1].State == PartState.Running && a.Parts[2].State == PartState.Waiting);
        _activities.ShouldContain(a => a.Phase == StepPhase.Acting && a.Parts![1].State == PartState.Done && a.Parts[2] == new StepPart(StepPartKind.Do, PartState.Running, "Clicking…"));
        _activities.ShouldContain(a => a.Parts![2].State == PartState.Done && a.Parts[3] == new StepPart(StepPartKind.Check, PartState.Running, "Looking at what changed…"));
        _activities[^1].Parts![3].State.ShouldBe(PartState.NotSure);
    }

    [Fact]
    public async Task A_check_that_waits_for_the_text_has_found_its_element()
    {
        await RunAsync(["expect the search box contains \"dogs\""], wait: TimeSpan.FromMilliseconds(200));

        _activities.ShouldContain(a => a.Phase == StepPhase.Waiting && a.Parts![1].State == PartState.Done && a.Parts[2].State == PartState.Running);
    }

    [Theory]
    [InlineData("expect the search box contains \"dogs\"")]
    [InlineData("expect no search box")]
    [InlineData("expect no \"Results\"")]
    public async Task On_a_picture_a_check_that_waits_has_found_its_element(string line)
    {
        var window = new ChangingWindow(
            _ => (Window.Bounds, [("Results", new ScreenRect(10, 60, 80, 16))]),
            (_, _) => ChangingWindow.Found(Drawn(1, "Edit", "ana@home.ro")));
        _adapter = window;

        await RunAsync([line], wait: TimeSpan.FromMilliseconds(200), textReader: window);

        _activities.ShouldContain(a => a.Phase == StepPhase.Waiting && a.Parts![1].State == PartState.Done && a.Parts[2].State == PartState.Running);
    }

    [Theory]
    [InlineData("expect no results")]
    [InlineData("expect no \"Results\"")]
    public async Task What_is_still_shown_is_found_while_the_check_waits(string line)
    {
        ModelPoints("results", 3);

        await RunAsync([line], wait: TimeSpan.FromMilliseconds(200));

        _activities.ShouldContain(a => a.Phase == StepPhase.Waiting && a.Parts![1].State == PartState.Done && a.Parts[2].State == PartState.Running);
    }

    [Fact]
    public async Task Without_parts_nothing_is_reported()
    {
        var result = await RunAsync(["click the search button", "expect the cart"], parts: false);

        result.Steps.ShouldAllBe(s => s.Parts == null);
        _activities.ShouldAllBe(a => a.Parts == null);
        _activities.Select(a => a.Phase).ShouldBe([StepPhase.Reading, StepPhase.Finding, StepPhase.Acting, StepPhase.Reading, StepPhase.Finding]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Parts_cost_no_reading(bool parts)
    {
        await RunAsync(["click the search button", "press enter", "expect the results"], parts: parts);

        await _adapter.Received(3).GetScreenStateAsync(Arg.Any<CancellationToken>());
    }

    // A tab that is already open: the click is right, and nothing has to change.
    [Fact]
    public async Task A_click_that_changes_nothing_is_done_but_not_sure()
    {
        var result = await RunAsync(["click the search button"], wait: Quick);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(result.Steps[0]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "Nothing changed on the screen"));
        await WasRead(4);
    }

    [Theory]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(5, 4)]
    public async Task A_slow_page_gets_two_more_looks(int changesAt, int readings)
    {
        ShowsInTurn(i => i < changesAt ? State("Shop", Window, SearchButton) : State("Shop", Window, SearchButton, Results));

        var result = await RunAsync(["click the search button"], wait: Quick);

        CheckOf(result.Steps[0]).Text.ShouldBe(changesAt <= 4 ? "The screen changed" : "Nothing changed on the screen");
        await WasRead(readings);
    }

    [Fact]
    public async Task The_next_step_starts_from_the_last_reading()
    {
        ShowsInTurn(i => State($"Shop {i}", Window, SearchButton));

        var result = await RunAsync(["click the search button", "click the search button", "click the search button"], wait: Quick);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Select(s => s.Parts![0].Text).ShouldBe(["Shop 1", "Shop 2", "Shop 3"]);
        result.Steps.ShouldAllBe(s => CheckOf(s) == new StepPart(StepPartKind.Check, PartState.Done, "The page changed"));
        await WasRead(4);
    }

    [Fact]
    public async Task A_step_waits_for_what_the_last_reading_doesnt_show_yet()
    {
        ShowsInTurn(i => i switch { 1 => State("Shop", Window, SearchButton), 2 => State("Loading", Window, SearchButton), _ => State("Shop", Window, Results) });

        var result = await RunAsync(["click the search button", "expect the results"], wait: TimeSpan.FromSeconds(1));

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        await WasRead(3);
    }

    // "Is gone" needs two readings that agree: a page that is still opening shows nothing yet.
    [Fact]
    public async Task What_is_gone_from_the_last_reading_is_looked_for_once_more()
    {
        ShowsInTurn(i => i == 2 ? State("Loading", Window, SearchButton) : State("Shop", Window, SearchButton, Results));

        var result = await RunAsync(["click the search button", "expect no \"Results\""], wait: Quick);

        result.Steps[1].Outcome.ShouldBe(StepOutcome.CheckFailed);
    }

    [Fact]
    public async Task The_last_reading_hides_a_secret_that_was_just_typed()
    {
        _secrets.GetAsync("login", Arg.Any<CancellationToken>()).Returns("hunter22");
        ShowsInTurn(i => State(i == 1 ? "Shop" : "Hello hunter22", Window, SearchBox with { Value = i == 1 ? "" : "hunter22" }, SearchButton));
        List<ScreenState> asked = [];
        await _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Do<ScreenState>(asked.Add), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());

        var result = await RunAsync(["type \"{{secret:login}}\" into the search box", "click the search button"]);

        CheckOf(result.Steps[0]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Typed, not shown here"));
        result.Steps[1].Parts![0].Text.ShouldBe("Hello ***");
        asked[^1].WindowTitle.ShouldBe("Hello ***");
        asked[^1].Elements[1].Value.ShouldBe("***");
        Told().ShouldNotContain("hunter22");
    }

    [Fact]
    public async Task The_next_step_reads_the_text_of_the_last_reading()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Saved", new ScreenRect(10, 200, 60, 16), 0.9)]);
        ShowsInTurn(i => State($"Shop {i}", Window, SearchButton) with { ScreenshotPng = Picture(0) });

        var result = await RunAsync(["click the search button", "expect \"Saved\""], textReader: reader);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        await WasRead(2);
        await reader.Received(1).ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task After_a_question_the_window_is_read_again()
    {
        ShowsInTurn(i => State($"Shop {i}", Window, SearchButton, Delete));

        await RunAsync(["click the search button", "click the delete button"], approveRisky: _ => Task.FromResult(true));

        // One before, one after the first click, two after the question, one after the second click.
        await WasRead(5);
    }

    [Fact]
    public async Task The_picture_saved_is_the_one_from_before_the_action()
    {
        ShowsInTurn(i => State($"Shop {i}", Window, SearchButton) with { ScreenshotPng = Picture(i * 60) });

        var step = await StepAsync("press enter");

        CheckOf(step).State.ShouldBe(PartState.Done);
        (await File.ReadAllBytesAsync(step.ScreenshotPath!, Ct)).ShouldBe(Picture(60));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_window_that_closes_after_a_step_leaves_it_done(bool isLast)
    {
        ShowsInTurn(i => i == 1 ? State("Shop", Window, SearchButton) : throw new InvalidOperationException("The app is closed."));

        var result = await RunAsync(isLast ? ["click the search button"] : ["click the search button", "press enter"], wait: Quick);

        result.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(result.Steps[0]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "VERA can't see the window now"));
        result.Verdict.ShouldBe(isLast ? Verdict.Passed : Verdict.Inconclusive);
        if (!isLast)
        {
            result.Steps[1].Message.ShouldBe("The app is closed.");
        }
    }

    // As when the model that lists the elements can't be reached: the step was done, and only the next one needs the window.
    [Fact]
    public async Task Any_other_error_after_a_step_leaves_it_done_too()
    {
        ShowsInTurn(i => i == 1 ? State("Shop", Window, SearchButton) : throw new HttpRequestException("No connection."));

        var result = await RunAsync(["click the search button", "press enter"], wait: Quick);

        result.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.Done);
        result.StoppedBy.ShouldBeOfType<HttpRequestException>();
    }

    [Fact]
    public async Task The_tester_can_stop_while_VERA_looks_at_what_changed()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        ShowsInTurn(i =>
        {
            if (i == 2)
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }

            return State("Shop", Window, SearchButton);
        });

        var result = await RunAsync(["click the search button"], wait: Quick, ct: stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Steps.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0, "I can't find \"the cart\" on this screen. There is no such element. Step 2 didn't seem to change anything.")]
    [InlineData(4, "I can't find \"the cart\" on this screen. There is no such element. Step 6 didn't seem to change anything.")]
    public async Task A_failed_step_names_the_step_that_changed_nothing(int stepsBefore, string message)
    {
        var result = await RunAsync(["click the search button", "press enter", "type \"cats\" into the search box", "click the cart"], stepsBefore: stepsBefore);

        CheckOf(result.Steps[2]).Text.ShouldBe("The field shows something else");
        result.Steps[^1].Message.ShouldBe(message);
        result.Steps.Take(3).ShouldAllBe(s => !s.Message.Contains("didn't seem", StringComparison.Ordinal));
        Told().ShouldNotContain("didn't seem");
    }

    // The model's words end the message, however it wrote them.
    [Theory]
    [InlineData("Not there", "Not there.")]
    [InlineData("Not there.", "Not there.")]
    [InlineData("Not there!", "Not there!")]
    [InlineData("Is it there?", "Is it there?")]
    [InlineData("Still loading…", "Still loading…")]
    [InlineData("I only see \"Basket\"", "I only see \"Basket\".")]
    [InlineData("Not there (only a basket)", "Not there (only a basket).")]
    public async Task A_failed_check_names_the_step_that_changed_nothing(string reason, string told)
    {
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, reason));

        var result = await RunAsync(["press enter", "expect the cart"]);

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Steps[1].Message.ShouldBe($"I can't find \"the cart\" on this screen. {told} Step 1 didn't seem to change anything.");
    }

    [Theory]
    [InlineData("type \"cats\" into the search box")]
    [InlineData("scroll down until the results")]
    [InlineData("hover over the results")]
    public async Task Only_a_step_that_changed_nothing_is_named(string line)
    {
        var result = await RunAsync([line, "click the cart"]);

        result.Steps[1].Message.ShouldBe("I can't find \"the cart\" on this screen. There is no such element.");
    }

    [Fact]
    public async Task What_needs_no_scrolling_is_already_in_view()
    {
        CheckOf(await StepAsync("scroll down until the results")).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Already in view"));

        await WasRead(1);
    }

    [Fact]
    public async Task Scrolling_to_something_changes_the_screen()
    {
        ShowsInTurn(i => i == 1 ? State("Shop", Window, SearchButton) : State("Shop", Window, Results));

        var step = await StepAsync("scroll down until the results");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "The screen changed"));
    }

    [Fact]
    public async Task A_replay_checks_the_effect_without_the_model()
    {
        ShowsInTurn(i => State($"Shop {i}", Window, SearchBox with { Value = i == 1 ? "" : "cats" }, SearchButton));
        string[] lines = ["type \"cats\" into the search box", "click the search button"];
        var first = await RunAsync(lines);
        _llm.ClearReceivedCalls();

        var replay = await RunAsync(lines, replay: ReplaySource.Load(first.Folder));

        replay.Verdict.ShouldBe(Verdict.Passed);
        replay.Steps.Select(s => CheckOf(s).Text).ShouldBe(["The text is in the field", "The page changed"]);
        await _llm.DidNotReceive().DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    // The field is a box the model drew: a new reading has no such element, only the text in its place.
    [Theory]
    [InlineData("dogs", PartState.Done, "The text is in the field")]
    [InlineData("birds", PartState.NotSure, "The field shows something else")]
    public async Task On_a_picture_the_typed_text_is_read_in_the_field(string shown, PartState state, string text)
    {
        var box = new ScreenRect(10, 100, 200, 30);
        var window = new DrawnBoxWindow(Window.Bounds);
        window.Draws("the search box", DrawnBoxWindow.Box("Edit", "Search", box with { X = 110, Y = 200 }));
        _adapter = window.Adapter;
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText(shown, box with { Width = 40 }, 0.9)]);

        var step = (await RunAsync(["type \"dogs\" into the search box"], textReader: reader)).Steps.ShouldHaveSingleItem();

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, state, text));
        Told().ShouldNotContain(shown);
    }

    [Fact]
    public async Task On_a_picture_a_typed_secret_is_not_read_back()
    {
        _secrets.GetAsync("login", Arg.Any<CancellationToken>()).Returns("hunter22");
        var window = new DrawnBoxWindow(Window.Bounds);
        window.Draws("the password box", DrawnBoxWindow.Box("Edit", "Password", new ScreenRect(110, 200, 200, 30)));
        _adapter = window.Adapter;
        var reader = Substitute.For<ITextReader>();

        var step = (await RunAsync(["type \"{{secret:login}}\" into the password box"], textReader: reader)).Steps.ShouldHaveSingleItem();

        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Typed, not shown here"));
        await reader.DidNotReceive().ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>());
    }

    // The second step asks the model on the reading the first one ended with, and its box goes into that reading.
    [Fact]
    public async Task On_a_picture_the_next_step_starts_from_the_last_reading()
    {
        var field = DrawnBoxWindow.Box("Edit", "Search", new ScreenRect(110, 200, 200, 30));
        var button = DrawnBoxWindow.Box("Button", "Go", new ScreenRect(320, 200, 60, 30));
        var window = new DrawnBoxWindow(Window.Bounds);
        window.Draws("the search box", field);
        window.Draws("the go button", button);
        _adapter = window.Adapter;
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("dogs", new ScreenRect(12, 102, 40, 26), 0.9)]);

        var result = await RunAsync(["type \"dogs\" into the search box", "click the go button"], textReader: reader);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        result.Steps.Select(s => CheckOf(s).Text).ShouldBe(["The text is in the field", "Nothing changed on the screen"]);
        result.Steps[1].Parts![1].Text.ShouldBe("button \"Go\"");
        await WasRead(3);

        // Each box is the only one in its reading: the field's isn't handed over.
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "dogs", Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(1), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task On_a_picture_a_box_the_model_drew_is_no_change()
    {
        var window = new DrawnBoxWindow(Window.Bounds);
        window.Draws("the search button", DrawnBoxWindow.Box("Button", "Search", new ScreenRect(110, 200, 60, 20)));
        _adapter = window.Adapter;

        CheckOf(await StepAsync("click the search button")).Text.ShouldBe("Nothing changed on the screen");
    }

    // Going to a site: an address typed into the address bar, then enter.

    [Fact]
    public async Task The_site_that_was_typed_opens()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("en.wikipedia.org"));

        var result = await RunAsync(ToWikipedia, "Google Chrome", wait: Long);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        result.Steps[1].Parts.ShouldBe([
            new(StepPartKind.Page, PartState.Done, "google.com"),
            new(StepPartKind.Do, PartState.Done, "pressed enter"),
            new(StepPartKind.Check, PartState.Done, "Opened en.wikipedia.org")]);
        await WasRead(6);
    }

    [Fact]
    public async Task A_slow_site_is_waited_for()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), OnceTyped("google.com"), Site(null), OnceTyped("google.com"), OnceTyped("google.com"), Site("wikipedia.org"));

        CheckOf(await EnterAsync(Long)).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
        await WasRead(10);
    }

    [Fact]
    public async Task A_site_that_sends_you_elsewhere_goes_on()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("login.example.com"));

        var result = await RunAsync([.. ToWikipedia, "expect \"Shop\""], "Google Chrome", wait: Long);

        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "Opened login.example.com instead of wikipedia.org"));
        result.Steps[1].Outcome.ShouldBe(StepOutcome.Done);
        result.Steps.Count.ShouldBe(3);
        await _adapter.Received(1).PressKeyAsync("enter", Arg.Any<CancellationToken>());
    }

    // Seen twice in a row, another site is where the browser stays; once, it may only be passing through.
    [Fact]
    public async Task A_site_that_is_passed_through_isnt_where_it_ends()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("a.example.com"), Site("b.example.com"), OnceTyped("google.com"), Site("b.example.com"), Site("wikipedia.org"));

        CheckOf(await EnterAsync(Long)).Text.ShouldBe("Opened wikipedia.org");
        await WasRead(10);
    }

    [Fact]
    public async Task Another_site_is_read_twice()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("login.example.com"));

        await EnterAsync(Long);

        await WasRead(6);
    }

    [Fact]
    public async Task A_site_that_cant_be_read_goes_on()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site(null));

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "VERA can't read which site is open"));
    }

    [Fact]
    public async Task A_page_that_stays_stops_the_test()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), OnceTyped("google.com"));

        var result = await RunAsync([.. ToWikipedia, "expect the results"], "Google Chrome", wait: Quick);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.Count.ShouldBe(2);
        result.Steps[1].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[1].Message.ShouldBe("VERA couldn't get to wikipedia.org. It is still on google.com.");
        result.Steps[1].Parts.ShouldBe([
            new(StepPartKind.Page, PartState.Done, "google.com"),
            new(StepPartKind.Do, PartState.Done, "pressed enter"),
            new(StepPartKind.Check, PartState.Failed, "Still on google.com, not on wikipedia.org")]);
    }

    // Such a page has no site to compare, but it says itself that it is the same one. The bar still shows what was typed, or is empty again.
    [Theory]
    [InlineData("chrome://newtab/", "New Tab - Google Chrome", "an empty page", "wikipedia.org")]
    [InlineData("chrome://newtab/", "New Tab - Google Chrome", "an empty page", "")]
    [InlineData("edge://newtab/", "New tab - Personal - Microsoft\u200b Edge", "an empty page", "wikipedia.org")]
    [InlineData("about:blank", "about:blank - Google Chrome", "an empty page", "wikipedia.org")]
    [InlineData("chrome://settings/", "Settings - Google Chrome", "Settings", "wikipedia.org")]
    [InlineData("chrome://settings/", "Settings - Google Chrome", "Settings", "chrome://settings")]
    [InlineData("chrome://version/", "Google Chrome", "a page of its own", "wikipedia.org")]
    public async Task A_page_of_the_browsers_own_that_stays_stops_the_test_when_the_wait_is_over(string address, string title, string shown, string bar)
    {
        Goes(from: OwnPage(address, title), OwnPage(address, title, "wikipedia.org"), OwnPage(address, title, bar));

        var result = await RunAsync([.. ToWikipedia, "press tab"], "Google Chrome", wait: Quick);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps.Count.ShouldBe(2);
        result.Steps[1].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[1].Message.ShouldBe($"VERA couldn't get to wikipedia.org. It is still on {shown}.");
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Failed, $"Still on {shown}, not on wikipedia.org"));
        result.Steps[1].Duration.ShouldBeGreaterThanOrEqualTo(Quick);
    }

    [Theory]
    [InlineData("chrome://newtab/")]
    [InlineData("about:blank")]
    public async Task A_new_tab_that_is_still_loading_is_waited_for(string address)
    {
        var loading = OwnPage(address, "New Tab", "wikipedia.org");
        Goes(from: OwnPage(address, "New Tab"), loading, loading, loading, loading, Site("wikipedia.org"));

        var step = await EnterAsync(Long);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
        await WasRead(9);
    }

    // Another title, or another page of the browser's own: something happened, so the test goes on.
    [Theory]
    [InlineData("chrome://newtab/", "wikipedia.org")]
    [InlineData("chrome://settings/", "New Tab")]
    public async Task A_page_of_the_browsers_own_that_changed_goes_on(string address, string title)
    {
        Goes(from: OwnPage("chrome://newtab/", "New Tab"), OwnPage("chrome://newtab/", "New Tab", "wikipedia.org"), OwnPage(address, title, "wikipedia.org"));

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "VERA can't read which site is open"));
    }

    [Fact]
    public async Task An_error_page_stops_the_test()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("chromewebdata", "wikipedia.org", "wikipedia.org - Google Chrome"));

        var result = await RunAsync(ToWikipedia, "Google Chrome", wait: Quick);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Steps[1].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[1].Message.ShouldBe("VERA couldn't get to wikipedia.org. The browser shows an error.");
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Failed, "The page couldn't be opened"));
    }

    // The error page of the last try is still there while the site opens.
    [Fact]
    public async Task An_error_page_from_before_is_waited_out()
    {
        Goes(from: Site("chromewebdata"), OnceTyped("chromewebdata"), OnceTyped("chromewebdata"), Site("wikipedia.org"));

        CheckOf(await EnterAsync(Long)).Text.ShouldBe("Opened wikipedia.org");
    }

    // The same address typed again: its old error page says nothing about this try, however often it is read.
    [Fact]
    public async Task The_old_error_page_of_the_same_address_is_waited_out()
    {
        var old = Site("chromewebdata", "wikipedia.org", "wikipedia.org");
        Goes(from: old, typed: old, old, old, Site("wikipedia.org"));

        var step = await EnterAsync(Long);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).Text.ShouldBe("Opened wikipedia.org");
    }

    [Fact]
    public async Task An_old_error_page_that_stays_stops_the_test_when_the_wait_is_over()
    {
        var old = Site("chromewebdata", "wikipedia.org", "wikipedia.org");
        Goes(from: old, typed: old, old);

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        CheckOf(step).Text.ShouldBe("The page couldn't be opened");
        step.Duration.ShouldBeGreaterThanOrEqualTo(Quick);
    }

    // Another site's error page, or a warning, that was there before the address was typed.
    [Theory]
    [InlineData("example.com - Google Chrome")]
    [InlineData("Privacy error - Google Chrome")]
    public async Task Any_error_page_that_stays_stops_the_test_when_the_wait_is_over(string title)
    {
        var old = Site("chromewebdata", "example.com", title);
        Goes(from: old, typed: Site("chromewebdata", "wikipedia.org", title), Site("chromewebdata", "wikipedia.org", title));

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA couldn't get to wikipedia.org. The browser shows an error.");
        CheckOf(step).Text.ShouldBe("The page couldn't be opened");
    }

    // The site was open before, so its name says nothing until the page is another one.
    [Fact]
    public async Task A_check_isnt_made_on_the_page_from_before()
    {
        var cat = Site("en.wikipedia.org", title: "Cat - Wikipedia");
        Goes(from: cat, Site("en.wikipedia.org", "wikipedia.org", "Cat - Wikipedia"), cat, cat, Site("en.wikipedia.org", title: "Wikipedia"));

        var result = await RunAsync([.. ToWikipedia, "expect title contains \"Cat\""], "Google Chrome", wait: TimeSpan.FromSeconds(1));

        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened en.wikipedia.org"));
        result.Verdict.ShouldBe(Verdict.Failed);
    }

    [Theory]
    [InlineData("ro.wikipedia.org", "en.wikipedia.org", "Still on ro.wikipedia.org")]
    [InlineData("docs.google.com", "mail.google.com", "Still on docs.google.com")]
    [InlineData("wikipedia.org", "wikipedia.org", "The page didn't change")]
    public async Task A_site_that_was_open_and_didnt_change_goes_on(string open, string typed, string said)
    {
        foreach (var reading in new[] { "windows", "mac", "picture" })
        {
            ScreenState Reads(string bar) => reading == "windows" ? Site(open, bar) : Unsaid(bar, "Page", reading == "picture");
            Goes(from: Reads(open), Reads(typed), Reads(typed));

            var result = await RunAsync([$"type \"{typed}\" into the address bar", "press enter", "press tab"], "Google Chrome", wait: Quick);

            result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
            result.Steps.Count.ShouldBe(3);
            CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, said), reading);
            result.Steps[1].Duration.ShouldBeGreaterThanOrEqualTo(Quick);
        }
    }

    // The old title names the site too, and one misread letter in the address bar of a picture is another address.
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "")]
    [InlineData(true, "wikipedla.org")]
    public async Task An_address_bar_that_reads_differently_opens_nothing_by_itself(bool picture, string bar)
    {
        ScreenState Cat(string address) => Unsaid(address, "Cat - Wikipedia", picture);
        Goes(from: Cat("en.wikipedia.org"), Cat("wikipedia.org"), Cat(bar));

        var result = await RunAsync([.. ToWikipedia, "expect title contains \"Cat\""], "Google Chrome", wait: Quick);

        result.Steps.Count.ShouldBe(3);
        result.Steps[1].Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "Still on en.wikipedia.org"));
        Told().ShouldNotContain("Opened");
    }

    [Theory]
    [InlineData(false, "", "Wikipedia", "Images", "wikipedia.org")]
    [InlineData(true, "", "Wikipedia", "Images", "wikipedia.org")]
    [InlineData(true, "wikipedla.org", "Wikipedia", "Images", "wikipedla.org")]
    [InlineData(false, "", "Cat - Wikipedia", "The free encyclopedia", "wikipedia.org")]
    [InlineData(true, "", "Cat - Wikipedia", "The free encyclopedia", "wikipedia.org")]
    [InlineData(true, "wikipedla.org", "Cat - Wikipedia", "The free encyclopedia", "wikipedla.org")]
    public async Task A_site_that_was_open_has_opened_when_the_title_or_the_page_changed(bool picture, string bar, string title, string onPage, string opened)
    {
        ScreenState Cat(string address) => Unsaid(address, "Cat - Wikipedia", picture);
        Goes(from: Cat("en.wikipedia.org"), Cat("wikipedia.org"), Cat("wikipedia.org"), Unsaid(bar, title, picture, onPage));

        CheckOf(await EnterAsync(Long)).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, $"Opened {opened}"));
    }

    [Theory]
    [InlineData("https://en.wikipedia.org/wiki/Dog", "Page")]
    [InlineData("https://en.wikipedia.org/wiki/Cat", "Dog")]
    public async Task A_site_that_was_open_is_opened_once_its_page_changed(string address, string title)
    {
        ScreenState Reads(string at, string named, string bar) => State(named, [.. Browsers(at, bar), Results with { Bounds = new ScreenRect(110, 200, 200, 20) }]);
        var old = Reads("https://en.wikipedia.org/wiki/Cat", "Page", "wikipedia.org");
        Goes(from: Reads("https://en.wikipedia.org/wiki/Cat", "Page", "en.wikipedia.org"), old, old, old, Reads(address, title, "en.wikipedia.org"));

        CheckOf(await EnterAsync(Long)).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened en.wikipedia.org"));
        await WasRead(8);
    }

    // In Computer vision a step waits longer, but a page that was loaded again may never look different.
    [Fact]
    public async Task A_site_that_was_open_is_never_waited_for_longer_than_usual()
    {
        var old = Unsaid("wikipedia.org", "Wikipedia", picture: true);
        Goes(from: old, old, old);

        var step = await EnterAsync(StepRunner.VisionWait);

        CheckOf(step).Text.ShouldBe("The page didn't change");
        step.Duration.ShouldBeInRange(StepRunner.DefaultWait, StepRunner.DefaultWait * 2);
    }

    // The address can be there before anything of the page is, and the next steps are written for what the last reading shows.
    [Fact]
    public async Task A_page_that_is_still_empty_is_waited_for()
    {
        var empty = State("Page", Browsers("https://wikipedia.org/", "wikipedia.org"));
        Goes(from: Site("google.com"), OnceTyped("google.com"), empty, empty, Site("wikipedia.org", title: "Wikipedia"));

        var result = await RunAsync([.. ToWikipedia, "press tab"], "Google Chrome", wait: Quick);

        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
        await _adapter.Received(1).PressKeyAsync("tab", Arg.Any<CancellationToken>());

        // Two before the address is typed, two before enter, two of the empty page, two of the whole one, and three after tab, which changes nothing.
        await WasRead(11);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_page_that_doesnt_settle_is_open_after_three_more_looks(bool isEmpty)
    {
        ScreenState Reads(int i) => isEmpty ? State("Page", Browsers("https://wikipedia.org/")) : Site("wikipedia.org", title: $"News {i}");
        Goes(from: Site("google.com"), OnceTyped("google.com"), [.. Enumerable.Range(1, 9).Select(Reads)]);

        CheckOf(await EnterAsync(Quick)).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
        await WasRead(8);
    }

    [Fact]
    public async Task What_comes_after_the_site_opened_doesnt_take_it_back()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("wikipedia.org"), Site("chromewebdata", "wikipedia.org", "wikipedia.org"));

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
    }

    [Fact]
    public async Task A_site_that_opened_stays_opened_when_the_window_cant_be_read_again()
    {
        var readings = 0;
        var keyboard = Tabs(Site("google.com"), EmptyTab);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            keyboard is [] ? Site("google.com")
            : keyboard[^1] != "enter" ? EmptyTab("wikipedia.org")
            : ++readings == 1 ? Site("wikipedia.org") : throw new InvalidOperationException("The app is closed."));

        CheckOf(await EnterAsync(Quick)).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
    }

    [Theory]
    [InlineData("wikipedia.org", "google.com", StepOutcome.NotDone)]
    [InlineData("wikipedia.org", "login.example.com", StepOutcome.Done)]
    public async Task Without_a_wait_the_window_is_read_once(string typed, string after, StepOutcome outcome)
    {
        Goes(from: Site("google.com"), OnceTyped("google.com", typed), Site(after, bar: typed));

        (await EnterAsync(TimeSpan.Zero)).Outcome.ShouldBe(outcome);
        await WasRead(5);
    }

    [Fact]
    public async Task A_page_that_stays_goes_on_without_parts()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), OnceTyped("google.com"));

        var result = await RunAsync(ToWikipedia, "Google Chrome", wait: Quick, parts: false);

        result.Verdict.ShouldBe(Verdict.Passed);
        await WasRead(4);
    }

    [Fact]
    public async Task Only_the_site_of_an_address_is_told()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), OnceTyped("google.com"));

        var result = await RunAsync(["type \"https://wikipedia.org/reset?token=1\" into the address bar", "press enter"], "Google Chrome", wait: Quick);

        result.Steps[1].Message.ShouldBe("VERA couldn't get to wikipedia.org. It is still on google.com.");
        Told().ShouldNotContain("token");
    }

    // The address bar shows what was typed at once, while the old page is still there. The list of suggestions under it isn't the page.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_address_that_is_only_typed_hasnt_opened(bool picture)
    {
        Goes(from: Unsaid("google.com", "Google", picture), Unsaid("wikipedia.org", "Google", picture, "Images", "Cats on Wikipedia"), Unsaid("wikipedia.org", "Google", picture));

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.NotDone);

        // A line read off a picture can be misread, so the message doesn't say where the browser is.
        step.Message.ShouldBe(picture ? "VERA couldn't get to wikipedia.org." : "VERA couldn't get to wikipedia.org. It is still on google.com.");
        step.Parts![0].Text.ShouldBe("google.com");
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.Failed, "Still on google.com, not on wikipedia.org"));
    }

    [Theory]
    [InlineData(false, "Wikipedia", "Images")]
    [InlineData(true, "Wikipedia", "Images")]
    [InlineData(false, "Google", "The free encyclopedia")]
    [InlineData(true, "Google", "The free encyclopedia")]
    public async Task An_address_has_opened_when_the_title_or_the_page_changed(bool picture, string title, string onPage)
    {
        Goes(from: Unsaid("google.com", "Google", picture), Unsaid("wikipedia.org", "Google", picture), Unsaid("wikipedia.org", title, picture, onPage));

        CheckOf(await EnterAsync(Long)).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
    }

    // Text is never read at quite the same place twice.
    [Fact]
    public async Task On_a_picture_lines_that_move_by_a_pixel_are_the_same_page()
    {
        var after = Unsaid("wikipedia.org", "Google", picture: true);
        Goes(
            from: Unsaid("google.com", "Google", picture: true), Unsaid("wikipedia.org", "Google", picture: true),
            after with { Elements = [.. after.Elements.Select(e => e.Id == 0 ? e : e with { Bounds = e.Bounds with { X = e.Bounds.X + 1 } })] });

        (await EnterAsync(Quick)).Outcome.ShouldBe(StepOutcome.NotDone);
    }

    // The address bar says the old site, but something is new: not enough to stop the test.
    [Fact]
    public async Task A_changed_page_with_the_old_address_goes_on()
    {
        Goes(from: Unsaid("google.com", "Google"), Unsaid("wikipedia.org", "Google"), Unsaid("google.com", "Google", picture: false, "News"));

        var step = await EnterAsync(Quick);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "Opened google.com instead of wikipedia.org"));
    }

    // It went somewhere and ended on the same site: a sign-in page that another site sends you to, or a search for what only looks like a site.
    [Theory]
    [InlineData("login.company.com", "shop.ro", "Sign in to Shop", false)]
    [InlineData("login.company.com", "shop.ro", "Sign in to Shop", true)]
    [InlineData("google.com", "node.js", "node.js - Google Search", false)]
    [InlineData("google.com", "node.js", "node.js - Google Search", true)]
    public async Task A_browser_that_ends_on_the_same_site_as_before_goes_on(string site, string typed, string title, bool mac)
    {
        if (mac)
        {
            Goes(from: Unsaid(site, "Start"), Unsaid(typed, "Start"), Unsaid(site, title, picture: false, "Results"));
        }
        else
        {
            Goes(from: Site(site), OnceTyped(site, typed), Site(site, title: title));
        }

        var step = await EnterAsync(Quick, typed);

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, $"Opened {site} instead of {typed}"));
    }

    // The same inbox again: only the address bar, which no longer shows what was typed, says that the browser went there.
    [Theory]
    [InlineData("windows")]
    [InlineData("mac")]
    [InlineData("picture")]
    public async Task A_site_that_sends_you_back_to_the_same_page_goes_on(string reading)
    {
        ScreenState Inbox(string bar) => reading == "windows" ? Site("mail.google.com", bar) : Unsaid(bar, "Inbox", reading == "picture");
        Goes(from: Inbox("mail.google.com"), Inbox("gmail.com"), Inbox("mail.google.com"));

        var step = await EnterAsync(Quick, "gmail.com");

        step.Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(step).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "Opened mail.google.com instead of gmail.com"));
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("mac")]
    public async Task A_site_that_opens_at_another_address_is_there_by_its_name(string reading)
    {
        const string Title = "Inbox (3) - ana@gmail.com - Gmail - Google Chrome";
        if (reading == "mac")
        {
            Goes(from: Unsaid("google.com", "Google"), Unsaid("gmail.com", "Google"), Unsaid("mail.google.com", Title));
        }
        else
        {
            Goes(from: Site("google.com"), OnceTyped("google.com", "gmail.com"), Site("mail.google.com", title: Title));
        }

        CheckOf(await EnterAsync(Long, "gmail.com")).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened mail.google.com"));
        await WasRead(6);
    }

    // With the typed address still in the bar, something new on the page can be an ad while the site is loading.
    [Fact]
    public async Task A_page_that_changes_while_the_site_loads_is_waited_for()
    {
        var ad = Site("google.com", "wikipedia.org", "News");
        Goes(from: Site("google.com"), OnceTyped("google.com"), ad, ad, ad, Site("wikipedia.org"));

        CheckOf(await EnterAsync(Long)).Text.ShouldBe("Opened wikipedia.org");
    }

    [Fact]
    public async Task A_page_that_stays_stops_the_test_also_when_the_address_bar_cant_be_read()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("google.com", bar: ""));

        (await EnterAsync(Quick)).Outcome.ShouldBe(StepOutcome.NotDone);
    }

    // While the page isn't listed, only the address bar is left, and it shows what was typed.
    [Theory]
    [InlineData("Page")]
    [InlineData("wikipedia.org")]
    public async Task One_reading_without_the_pages_address_opens_nothing(string title)
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site(null, title: title), Site("chromewebdata", "wikipedia.org", "wikipedia.org"));

        var step = await EnterAsync(Long);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        CheckOf(step).Text.ShouldBe("The page couldn't be opened");
    }

    // Chrome and Edge show their warnings at the same address as their errors. A tester can click through one.
    [Fact]
    public async Task A_warning_page_goes_on()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("chromewebdata", "wikipedia.org", "Privacy error - Google Chrome"));

        var result = await RunAsync([.. ToWikipedia, "press tab"], "Google Chrome", wait: Long);

        result.Steps.Count.ShouldBe(3);
        result.Steps[1].Outcome.ShouldBe(StepOutcome.Done);
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "The browser shows a warning"));
    }

    [Theory]
    [InlineData("wikipedia.org")]
    [InlineData("Privacy error")]
    public async Task An_error_or_warning_page_is_read_twice(string title)
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("chromewebdata", "wikipedia.org", title));

        await EnterAsync(Long);

        await WasRead(6);
    }

    [Fact]
    public async Task An_IP_address_is_checked_too()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com", "http://192.168.0.1/"), OnceTyped("google.com", "http://192.168.0.1/"));

        var step = await EnterAsync(Quick, "http://192.168.0.1/");

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA couldn't get to 192.168.0.1. It is still on google.com.");
    }

    [Fact]
    public async Task Typing_an_address_in_another_app_is_only_text()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), Site("google.com"));

        var result = await RunAsync(ToWikipedia, "Notepad", wait: Quick);

        result.Verdict.ShouldBe(Verdict.Passed);
        CheckOf(result.Steps[1]).Text.ShouldNotContain("google.com");
    }

    [Theory]
    [InlineData("type \"cats\" into the address bar", "press enter")]
    [InlineData("type \"{{secret:site}}\" into the address bar", "press enter")]
    [InlineData("type \"https://wikipedia.org/{{secret:site}}\" into the address bar", "press enter")]
    [InlineData("type \"wikipedia.org\" into the address bar", "press tab")]
    [InlineData("type \"wikipedia.org\" into the address bar", "press tab", "press enter")]
    [InlineData("type \"wikipedia.org\" into the page's search box", "press enter")]
    public async Task Enter_after_other_text_is_just_enter(params string[] lines)
    {
        _secrets.GetAsync("site", Arg.Any<CancellationToken>()).Returns("wikipedia.org");
        Tabs(Site("google.com"), EmptyTab);

        var result = await RunAsync(lines, "Google Chrome", wait: Quick);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        CheckOf(result.Steps[^1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.NotSure, "Nothing changed on the screen"));
    }

    [Fact]
    public async Task On_a_picture_only_a_field_at_the_top_is_the_address_bar()
    {
        Shows("Google", Unsaid("google.com", "Google", picture: true).Elements);

        var result = await RunAsync(["type \"wikipedia.org\" into the page's search box", "press enter"], "Google Chrome", wait: Quick);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        CheckOf(result.Steps[^1]).Text.ShouldBe("Nothing changed on the screen");
    }

    // The address bar is found without the model when only one field can be it.

    // The page has a search box of its own.
    [Theory]
    [InlineData("type \"cats\" into the address bar")]
    [InlineData("type \"cats\" into the URL bar")]
    [InlineData("click the address and search bar")]
    [InlineData("expect the address bar contains \"google\"")]
    public async Task The_address_bar_is_found_without_the_model(string line)
    {
        Tabs(Site("google.com"), EmptyTab);

        var step = await StepAsync(line, "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        FindOf(step).ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, "field \"Address\""));
        step.Found!.ShouldHaveSingleItem().Element!.Id.ShouldBe(1);
        await ModelWasAskedAsync(0);
    }

    // The keys go to the bar also when nobody can tell which of the two it is; then it isn't in the record.
    [Theory]
    [InlineData("google.com", 1)]
    [InlineData("", null)]
    public async Task Of_two_fields_at_the_top_the_one_with_an_address_is_the_address_bar(string address, int? found)
    {
        var search = new UiElement(4, "Edit", "Search the web", new ScreenRect(360, 110, 100, 20), true, "search", "cats");
        ScreenState With(string bar, string title) => State(title, [.. Unsaid(bar, title).Elements, search]);
        Tabs(With("shop.example", "Page"), typed => With(typed.Length == 0 ? address : typed, "New page"));

        var step = await StepAsync("type \"cats\" into the address bar", "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        (step.Found!.SingleOrDefault()?.Element?.Id).ShouldBe(found);
        await _adapter.Received(1).TypeAtFocusAsync("cats", Arg.Any<CancellationToken>());
        await ModelWasAskedAsync(0);
    }

    // As on a Mac: the page isn't listed, so the only field at the top can be the page's own search box.
    [Theory]
    [InlineData("google.com", "field \"Address\"")]
    [InlineData("shoes", "field \"address bar\"")]
    [InlineData("", "field \"address bar\"")]
    public async Task Without_the_page_the_only_field_at_the_top_needs_an_address(string text, string found)
    {
        Tabs(Unsaid("shop.example", "Page"), typed => Unsaid(typed.Length == 0 ? text : typed, "New page"));

        var step = await StepAsync("type \"cats\" into the address bar", "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.Done);
        FindOf(step).ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, found));
        await ModelWasAskedAsync(0);
    }

    [Theory]
    [InlineData("Notepad", "the address bar", 1)]
    [InlineData("Google Chrome", "the page's search box", 2)]
    public async Task In_another_app_or_for_another_field_the_model_is_asked(string app, string field, int id)
    {
        Shows("Page", Site("google.com").Elements);

        (await StepAsync($"type \"cats\" into {field}", app)).Outcome.ShouldBe(StepOutcome.Done);

        await _adapter.Received(1).TypeAsync(ActionTarget.Element(id), "cats", Arg.Any<CancellationToken>());
        await ModelWasAskedAsync(1);
    }

    // What the system calls the bar, but never what is in it.
    [Theory]
    [InlineData("Address and search bar", false, "field \"Address and search bar\"")]
    [InlineData("", false, "field \"address bar\"")]
    [InlineData("google.com/search?q=ana", false, "field \"address bar\"")]
    [InlineData("google.com", true, "field \"address bar\"")]
    [InlineData("ana's shoes", true, "field \"address bar\"")]
    public async Task What_the_address_bar_holds_is_in_no_part(string name, bool picture, string text)
    {
        ScreenState With(string bar, string title) => State(title, Window, Bar(bar) with { Name = name, Source = picture ? ElementSource.Vision : ElementSource.UiTree });
        Tabs(With("google.com", "Page"), typed => With(typed.Length == 0 ? "google.com" : typed, "New page"));

        FindOf(await StepAsync("type \"cats\" into the address bar", "Google Chrome")).Text.ShouldBe(text);

        await ModelWasAskedAsync(0);
    }

    // Every common browser opens a tab with these keys and has the focus in its address bar then, so nobody has to find it on the picture, and nothing on the
    // open page is lost: a page can take Ctrl+L for itself.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Another_site_opens_in_a_new_tab(bool picture)
    {
        var keyboard = picture ? PictureTabs("google.com") : Tabs(Site("google.com"), EmptyTab);

        var step = await StepAsync("type \"www.wikipedia.org\" into the address bar", "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        step.Message.ShouldBe($"typed into {(picture ? "field \"address bar\"" : "field \"Address\"")}, in a new tab");
        step.Parts!.ShouldBe([
            new(StepPartKind.Page, PartState.Done, "google.com"),
            new(StepPartKind.Find, PartState.Done, picture ? "field \"address bar\"" : "field \"Address\""),
            new(StepPartKind.Do, PartState.Done, "typed"),
            new(StepPartKind.Check, PartState.Done, "The text is in the field")]);
        keyboard.ShouldBe(["ctrl+t", "\"www.wikipedia.org\"", "delete"]);
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
        await ModelLocatedAsync(0);
        await ModelWasAskedAsync(0);
    }

    // Some sites keep who is signed in per tab. Only a bar that visibly takes the focus is typed into, and its text is selected then.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_same_site_stays_in_its_tab_when_the_bar_takes_the_focus(bool takesFocus)
    {
        var selected = Site("wikipedia.org") with { ScreenshotPng = PictureWith(Bar("").Bounds with { X = 50, Y = 10 }) };
        var plain = selected with { ScreenshotPng = PictureWith(null) };
        var keyboard = Tabs(plain, EmptyTab);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => keyboard switch
        {
            [] => plain,
            ["ctrl+l", ..] when takesFocus => selected,
            [.., "ctrl+t"] => EmptyTab(""),
            _ => keyboard.Contains("ctrl+t") ? EmptyTab("wikipedia.org/cats") : plain,
        });

        var step = await StepAsync("type \"wikipedia.org/cats\" into the address bar", "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        keyboard.ShouldBe(takesFocus ? ["ctrl+l", "\"wikipedia.org/cats\"", "delete"] : ["ctrl+l", "ctrl+t", "\"wikipedia.org/cats\"", "delete"]);
        step.Message.ShouldEndWith(takesFocus ? $"reached with {(OperatingSystem.IsMacOS() ? "Cmd+L" : "Ctrl+L")}" : "in a new tab");
    }

    // There is nothing to lose there. On a picture only the title says so.
    [Theory]
    [InlineData("chrome://newtab/", "New Tab - Google Chrome")]
    [InlineData(null, "New Tab - Google Chrome")]
    [InlineData(null, "Filă nouă - Google Chrome")]
    [InlineData(null, "New tab and 2 more pages - Personal - Microsoft\u200b Edge")]
    [InlineData(null, "Mozilla Firefox")]
    public async Task An_empty_tab_is_used_again(string? address, string title)
    {
        ScreenState Empty(string bar) => address is null ? Unsaid(bar, title) : OwnPage(address, title, bar);
        var keyboard = Tabs(Empty(""), Empty);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => Empty(keyboard.Count > 1 ? "cats" : ""));

        (await StepAsync("type \"cats\" into the address bar", "Google Chrome")).Outcome.ShouldBe(StepOutcome.Done);

        keyboard.ShouldBe(["ctrl+l", "\"cats\"", "delete"]);
    }

    // As in a site opened as an app: the new tab comes in another window, or nowhere.
    [Fact]
    public async Task Without_a_new_tab_nothing_is_typed()
    {
        var keyboard = Tabs(Site("google.com"), _ => Site("google.com"));

        var step = await StepAsync("type \"wikipedia.org\" into the address bar", "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA couldn't open a new tab in this window, so it typed nothing.");
        keyboard.ShouldBe(["ctrl+t"]);
    }

    // The title changed by itself, and the text went into the page.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_text_that_isnt_in_the_address_bar_is_undone(bool picture)
    {
        var keyboard = Tabs(Unsaid("google.com", "Page", picture), typed => Unsaid("google.com", "Page (1)", picture, "Images", typed));

        var result = await RunAsync(ToWikipedia, "Google Chrome");

        var step = result.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA couldn't see the text in the address bar, so it undid the typing and stopped.");
        keyboard.ShouldBe(["ctrl+t", "\"wikipedia.org\"", "ctrl+z"]);
    }

    // A field the system lists is clicked, as before; on the picture the keys go there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Clicking_the_address_bar_never_asks_the_model(bool picture)
    {
        if (picture)
        {
            _adapter = OnPicture().Adapter;
        }
        else
        {
            Shows("Page", Site("google.com").Elements);
        }

        var step = await StepAsync("click the address bar", "Google Chrome");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        await _adapter.Received(picture ? 1 : 0).PressKeyAsync("ctrl+l", Arg.Any<CancellationToken>());
        await _adapter.Received(picture ? 0 : 1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await ModelLocatedAsync(0);
        await ModelWasAskedAsync(0);
    }

    // The keys say nothing about where the bar is, and a typed secret is covered where it was typed.
    [Fact]
    public async Task A_secret_goes_into_the_field_that_was_found()
    {
        _secrets.GetAsync("site", Arg.Any<CancellationToken>()).Returns("intranet.example");
        Shows("Page", Site("google.com").Elements);

        (await StepAsync("type \"{{secret:site}}\" into the address bar", "Google Chrome")).Outcome.ShouldBe(StepOutcome.Done);

        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "intranet.example", Arg.Any<CancellationToken>());
        await _adapter.DidNotReceiveWithAnyArgs().TypeAtFocusAsync(default!, Ct);
    }

    // One or two letters of a line can be read wrong.
    [Theory]
    [InlineData("wikipedia.org")]
    [InlineData("https://www.wikipedia.org/")]
    [InlineData("Q www.wlkipedia.orq")]
    public async Task On_a_picture_the_address_that_was_typed_is_read_at_the_top(string read)
    {
        PictureTabs("google.com", typed => typed.Length == 0 ? "" : read);

        (await StepAsync("type \"https://www.wikipedia.org/\" into the address bar", "Google Chrome")).Outcome.ShouldBe(StepOutcome.Done);
    }

    // What an earlier test took for the address bar can be a field on the page.
    [Fact]
    public async Task What_is_remembered_doesnt_say_where_the_address_bar_is()
    {
        var folder = Path.Combine(_output, "memory");
        var memory = AppMemory.Open(folder, "Google Chrome", "Shop", isBrowser: true).ShouldNotBeNull();
        memory.Remember("the address bar", new ElementRecord("Edit", "Find", "find", 0, 150, 200, 200, 20));
        memory.Save();
        Tabs(Site("google.com", title: "Shop"), EmptyTab);

        await RunAsync(["type \"cats\" into the address bar"], "Google Chrome", memory: folder);

        await _adapter.Received(1).TypeAtFocusAsync("cats", Arg.Any<CancellationToken>());
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_replay_goes_to_the_address_bar_with_the_keys_too()
    {
        PictureTabs("google.com");
        var line = "type \"wikipedia.org\" into the address bar";
        var record = new RunRecord("Google Chrome", "Shop", DateTimeOffset.UnixEpoch, nameof(Verdict.Passed), [new StepRecord(1, line, nameof(StepOutcome.Done), "", [], null)]);

        var result = await RunAsync([line], "Google Chrome", replay: new ReplaySource("run", record));

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        await _adapter.Received(1).TypeAtFocusAsync("wikipedia.org", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task On_a_picture_the_site_is_checked_after_enter()
    {
        _adapter = OnPicture().Adapter;
        ScreenState Reads(string bar) => Unsaid(bar, "Page", picture: true);
        Goes(from: Reads("google.com"), Reads("wikipedia.org"), Reads("wikipedia.org"));

        var result = await RunAsync(ToWikipedia, "Google Chrome", wait: Quick);

        result.Steps[1].Outcome.ShouldBe(StepOutcome.NotDone);
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Failed, "Still on google.com, not on wikipedia.org"));
    }

    // An address of the test's own site that went into a field on a page: enter only searches for it there.
    private static readonly string[] SearchesForWikipedia = ["type \"www.wikipedia.org\" into the page's search box", "press enter"];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_address_that_was_only_searched_for_goes_into_the_address_bar(bool picture)
    {
        var keyboard = new List<string>();
        ScreenState On(string bar, string title, string onPage) => picture ? Unsaid(bar, title, picture: true, onPage) : Site(bar, title: title);
        SearchesFirst(keyboard, On("google.com", "Google", "Images"), On("google.com", "wikipedia - Google Search", "Results"), On("wikipedia.org", "Wikipedia", "The free encyclopedia"));

        var result = await RunAsync([.. SearchesForWikipedia, "expect title contains \"Wikipedia\""], "Google Chrome", wait: Quick, site: Wikipedia);

        result.Verdict.ShouldBe(Verdict.Passed, result.Steps[^1].Message);
        keyboard.ShouldBe(["enter", "ctrl+t", "www.wikipedia.org", "delete", "enter"]);
        result.Steps[1].Message.ShouldBe("pressed enter. The site didn't open from the field its address was typed into, so VERA typed it into the address bar.");
        result.Steps.Select(s => s.Detour).ShouldBe([null, "The site didn't open from the first field, so VERA opened it from the address bar.", null]);
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
    }

    [Fact]
    public async Task A_site_that_doesnt_open_on_the_second_try_either_stops_the_test()
    {
        var keyboard = new List<string>();
        SearchesFirst(keyboard, Site("google.com"), Site("google.com", title: "wikipedia - Google Search"), EmptyTab("www.wikipedia.org"));

        var result = await RunAsync([.. SearchesForWikipedia, "press tab"], "Google Chrome", wait: Quick, site: Wikipedia);

        result.Steps.Count.ShouldBe(2);
        result.Steps[1].Outcome.ShouldBe(StepOutcome.NotDone);
        result.Steps[1].Message.ShouldBe("VERA couldn't get to wikipedia.org. It is still on an empty page.");
        keyboard.ShouldBe(["enter", "ctrl+t", "www.wikipedia.org", "delete", "enter"]);
    }

    [Fact]
    public async Task An_address_that_opened_from_the_page_isnt_typed_again()
    {
        var keyboard = new List<string>();
        SearchesFirst(keyboard, Site("google.com"), Site("wikipedia.org"), Site("wikipedia.org"));

        var result = await RunAsync(SearchesForWikipedia, "Google Chrome", wait: Quick, site: Wikipedia);

        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "Opened wikipedia.org"));
        result.Steps[1].Message.ShouldBe("pressed enter");
        keyboard.ShouldBe(["enter"]);
    }

    // The tester may want just that: the search is what they test.
    [Theory]
    [InlineData(null, "google.com", "Searched for wikipedia.org, didn't open it", PartState.NotSure)]
    [InlineData("google.com", "google.com", "Searched for wikipedia.org, didn't open it", PartState.NotSure)]
    [InlineData("wikipedia.org", "wikipedia.org", "The page changed", PartState.Done)]
    public async Task An_address_that_isnt_where_the_test_goes_is_only_searched_for(string? site, string on, string check, PartState state)
    {
        var keyboard = new List<string>();
        SearchesFirst(keyboard, Site(on), Site(on, title: "wikipedia - Search"), Site("wikipedia.org"));

        var result = await RunAsync(SearchesForWikipedia, "Google Chrome", wait: Quick, site: site is null ? null : new TestSite(site));

        result.Verdict.ShouldBe(Verdict.Passed);
        CheckOf(result.Steps[1]).ShouldBe(new StepPart(StepPartKind.Check, state, check));
        keyboard.ShouldBe(["enter"]);
    }

    // The run passed, but what was typed isn't in the field: it may be the wrong one, and VERA would go straight to it next time.
    [Theory]
    [InlineData("ana@home.ro", false)]
    [InlineData("cats", true)]
    public async Task A_field_that_shows_something_else_isnt_remembered(string shows, bool remembered)
    {
        var folder = Path.Combine(_output, "memory");
        Shows("Shop", Window, SearchBox with { Value = shows });

        (await RunAsync(["type \"cats\" into the search box"], memory: folder)).Verdict.ShouldBe(Verdict.Passed);

        (AppMemory.Open(folder, "Shop", "Shop", isBrowser: false)!.Find("the search box") is not null).ShouldBe(remembered);
    }

    // The run passed, but nothing shows that this was the right button.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_click_that_changed_nothing_isnt_remembered(bool changes)
    {
        var folder = Path.Combine(_output, "memory");
        ShowsInTurn(n => State(changes && n > 1 ? "Shop - cats" : "Shop", Window, SearchBox, SearchButton));

        (await RunAsync(["click the search button"], memory: folder)).Verdict.ShouldBe(Verdict.Passed);

        (AppMemory.Open(folder, "Shop", "Shop", isBrowser: false)!.Find("the search button") is not null).ShouldBe(changes);
    }

    // It worked once, and the app is another one now. The run may pass or not.
    [Theory]
    [InlineData("press tab", Verdict.Passed)]
    [InlineData("expect the thank-you message", Verdict.Failed)]
    public async Task A_remembered_place_that_didnt_work_is_forgotten(string next, Verdict verdict)
    {
        var folder = Path.Combine(_output, "memory");
        Remembers(folder, "the search button", SearchButton);

        (await RunAsync(["click the search button", next], memory: folder)).Verdict.ShouldBe(verdict);

        AppMemory.Open(folder, "Shop", "Shop", isBrowser: false)!.Find("the search button").ShouldBeNull();
    }

    [Fact]
    public async Task Typing_that_did_nothing_in_a_remembered_field_asks_the_model()
    {
        var folder = Path.Combine(_output, "memory");
        Remembers(folder, "the box", SearchBox);
        AskedInTurn(Points(5, sure: true, new PlaceOption("the filter", "filter the list")));
        TypingShows(5, "cats");

        var step = (await RunAsync(["type \"cats\" into the box"], memory: folder)).Steps.ShouldHaveSingleItem();

        step.Message.ShouldBe("typed into field \"Filter products\" (element 5). Typing into field \"Search\" did nothing, so VERA used this place.");
        CheckOf(step).State.ShouldBe(PartState.Done);
        await ModelWasAskedAsync(1);
        AppMemory.Open(folder, "Shop", "Shop", isBrowser: false)!.Find("the box")!.Name.ShouldBe("Filter products");
    }

    private static void Remembers(string folder, string description, UiElement element)
    {
        var memory = AppMemory.Open(folder, "Shop", "Shop", isBrowser: false).ShouldNotBeNull();
        var b = element.Bounds;
        memory.Remember(description, new ElementRecord(element.Role, element.Name, element.Locator, 0, b.X, b.Y, b.Width, b.Height));
        memory.Save();
    }

    // What the model is told, and what it compared.
    private static readonly UiElement Filter = new(5, "Edit", "Filter products", new ScreenRect(110, 240, 200, 20), true, "filter", "");
    private static readonly PlaceOption ThePageSearch = new("The search box in the page", "It would search Google for it.");

    [Fact]
    public async Task The_model_is_told_what_is_typed_and_what_comes_next()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        var asked = AskedInTurn(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "Found it"));

        await RunAsync(
            ["type \"{{secret:pw}}\" into the search box", "click the search button", "type \"s3cret cats\" into the search box", "press enter", "expect the results"], "Shop.exe", trail: new SecretTrail());

        asked.Select(t => (t.Typing, t.Next)).ShouldBe([
            ("{{secret:pw}}", "click the search button"),
            (null, "type \"*** cats\" into the search box"),
            ("*** cats", "press enter"),
            (null, null)]);
        asked.Select(t => t.Compare).ShouldBe([true, true, true, false]);
        asked.ShouldAllBe(t => !t.Careful);
    }

    [Fact]
    public async Task The_place_that_wasnt_chosen_is_a_note_under_find()
    {
        AskedInTurn(Points(1, sure: true, new PlaceOption("the address bar", "open the site"), ThePageSearch));

        var step = await StepAsync("type \"cats\" into the box");

        FindOf(step).ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, "field \"Search\"") { Note = "Not the search box in the page: that would search Google for it" });
        step.Parts!.Where(p => p.Kind != StepPartKind.Find).ShouldAllBe(p => p.Note == null);
    }

    [Fact]
    public async Task One_place_needs_no_note()
    {
        AskedInTurn(Points(1, sure: false, ThePageSearch));

        FindOf(await StepAsync("type \"cats\" into the box")).Note.ShouldBeNull();
        await ModelWasAskedAsync(1);
    }

    [Fact]
    public async Task A_note_shows_no_typed_secret_and_no_address()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        AskedInTurn(
            Points(1, sure: true, new PlaceOption("the box", "take it")),
            Points(2, sure: true, new PlaceOption("the button", "go"), new PlaceOption("the link with s3cret", "open https://shop.ro/reset?token=1")));

        var result = await RunAsync(["type \"{{secret:pw}}\" into the box", "click the button"], trail: new SecretTrail());

        FindOf(result.Steps[1]).Note.ShouldBe("Not the link with ***: that would open shop.ro");
    }

    [Fact]
    public async Task When_the_model_isnt_sure_it_thinks_once_more()
    {
        var asked = AskedInTurn(
            Points(1, sure: false, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")),
            Points(5, sure: false, new PlaceOption("the filter", "filter the list"), new PlaceOption("the search box", "search the shop")));
        Shows("Shop", Window, SearchBox, SearchButton, Filter);

        var step = await StepAsync("type \"cats\" into the box");

        step.Message.ShouldBe("typed into field \"Filter products\" (element 5)");
        FindOf(step).Note.ShouldBe("Not the search box: that would search the shop");
        asked.Select(t => t.Careful).ShouldBe([false, true]);
        asked[1].Description.ShouldContain("Your last answer didn't fit: another place seems to fit as well.");
    }

    // VERA has an answer already: a busy model, or one whose free requests are used up, can't take it away.
    [Fact]
    public async Task An_error_at_the_second_look_keeps_the_first_answer()
    {
        SecondLook(_ => throw new HttpRequestException("Too many requests."));

        var result = await RunAsync(["type \"cats\" into the box", "press tab"]);

        result.StoppedBy.ShouldBeNull();
        result.Steps.Count.ShouldBe(2);
        result.Steps[0].Message.ShouldBe("typed into field \"Search\" (element 1)");
        FindOf(result.Steps[0]).ShouldBe(new StepPart(StepPartKind.Find, PartState.Done, "field \"Search\"") { Note = "Not the filter: that would filter the list" });
        await ModelWasAskedAsync(2);
    }

    [Fact]
    public async Task A_slow_second_look_keeps_the_first_answer()
    {
        SecondLook(async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("It never answers.");
        });

        var result = await RunAsync(["type \"cats\" into the box", "press tab"], secondLook: TimeSpan.FromMilliseconds(50));

        result.StoppedBy.ShouldBeNull();
        result.StoppedByTester.ShouldBeFalse();
        result.Steps[0].Message.ShouldBe("typed into field \"Search\" (element 1)");
    }

    [Fact]
    public async Task A_stop_during_the_second_look_stops_the_test()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        SecondLook(async ct =>
        {
            await stop.CancelAsync();
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The stop didn't reach the question.");
        });

        var result = await RunAsync(["type \"cats\" into the box"], ct: stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Steps.ShouldBeEmpty();
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    // A button for something to type into is no answer to go on with.
    [Fact]
    public async Task A_first_answer_that_cant_be_used_still_needs_the_second()
    {
        SecondLook(_ => throw new HttpRequestException("Too many requests."), first: Points(2, sure: true, new PlaceOption("the button", "search")));

        var result = await RunAsync(["type \"cats\" into the box"]);

        result.StoppedBy.ShouldBeOfType<HttpRequestException>();
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public async Task A_pick_that_doesnt_fit_is_thought_about_more()
    {
        var asked = AskedInTurn(Points(2, sure: true, new PlaceOption("the button", "search")), Points(1, sure: true, new PlaceOption("the box", "take the text")));

        (await StepAsync("type \"cats\" into the box")).Outcome.ShouldBe(StepOutcome.Done);

        asked.Select(t => t.Careful).ShouldBe([false, true]);
    }

    // Typing that did nothing at all: the other place is tried, once.
    [Fact]
    public async Task Typing_that_changed_nothing_goes_to_the_other_place_once()
    {
        AskedInTurn(
            Points(1, sure: true, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")),
            Points(5, sure: true, new PlaceOption("the filter", "filter the list")));
        TypingShows(5, "cats");

        var result = await RunAsync(["type \"cats\" into the box", "press tab"]);

        result.Steps[0].Message.ShouldBe("typed into field \"Filter products\" (element 5). Typing into field \"Search\" did nothing, so VERA used this place.");
        result.Steps.Select(s => s.Detour).ShouldBe(["Typing into field \"Search\" did nothing, so VERA used field \"Filter products\".", null]);
        FindOf(result.Steps[0]).Text.ShouldBe("field \"Filter products\"");
        CheckOf(result.Steps[0]).ShouldBe(new StepPart(StepPartKind.Check, PartState.Done, "The text is in the field"));
        result.Steps[0].Found!.ShouldHaveSingleItem().Element!.Id.ShouldBe(5);
        await _adapter.Received(2).TypeAsync(Arg.Any<ActionTarget>(), "cats", Arg.Any<CancellationToken>());
        await ModelWasAskedAsync(2);
    }

    // On a picture the name of a field is what VERA read there, which may be what it holds: only the step's words name it, and they are the same for both.
    [Fact]
    public async Task On_a_picture_a_second_try_names_no_field()
    {
        static UiElement Drawn(UiElement field) => field with { Source = ElementSource.Vision, Name = "my notes", Value = null };
        AskedInTurn(
            Points(1, sure: true, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")),
            Points(5, sure: true, new PlaceOption("the filter", "filter the list")));
        Shows("Shop", Window, Drawn(SearchBox), SearchButton, Drawn(Filter));

        var step = await StepAsync("type \"cats\" into the box");

        step.Outcome.ShouldBe(StepOutcome.Done, step.Message);
        step.Detour.ShouldBe("Typing into the first field did nothing, so VERA used another one.");
    }

    [Theory]
    [InlineData("type \"cats\" into the box", 1, false)] // The model saw no other place.
    [InlineData("type \"{{secret:pw}}\" into the box", 1, true)]
    [InlineData("click the box", 1, true)]
    public async Task Nothing_else_is_tried(string line, int questions, bool otherPlace)
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");
        PlaceOption[] places = [new("the search box", "search the shop"), new("the filter", "filter the list")];
        AskedInTurn(Points(1, sure: true, places[..(otherPlace ? 2 : 1)]), Points(5, sure: true, places[1]));
        Shows("Shop", Window, SearchBox, SearchButton, Filter);

        await StepAsync(line);

        await ModelWasAskedAsync(questions);
    }

    // A caret, or a letter VERA didn't read: the field looks other than before, so something may have been typed.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task A_field_that_looks_other_isnt_left(bool looksOther, int questions)
    {
        AskedInTurn(
            Points(1, sure: true, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")),
            Points(5, sure: true, new PlaceOption("the filter", "filter the list")));
        UiElement[] elements = [Window, SearchBox, SearchButton, Filter];
        var caret = SearchBox.Bounds with { X = SearchBox.Bounds.X - Window.Bounds.X + 3, Y = SearchBox.Bounds.Y - Window.Bounds.Y + 2, Width = 1, Height = 10 };
        ShowsInTurn(n => State("Shop", elements) with { ScreenshotPng = PictureWith(n > 1 && looksOther ? caret : null) });

        await StepAsync("type \"cats\" into the box");

        await ModelWasAskedAsync(questions);
    }

    [Fact]
    public async Task There_is_never_a_third_question()
    {
        AskedInTurn(
            Points(1, sure: false, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")));
        Shows("Shop", Window, SearchBox, SearchButton, Filter);

        (await StepAsync("type \"cats\" into the box")).Message.ShouldBe("typed into field \"Search\" (element 1)");

        await ModelWasAskedAsync(2);
    }

    // A field that writes a phone number its own way took it.
    [Fact]
    public async Task Text_the_field_changed_isnt_typed_again()
    {
        AskedInTurn(Points(1, sure: true, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")));
        TypingShows(1, "07 22 33");

        var step = await StepAsync("type \"072233\" into the box");

        CheckOf(step).Text.ShouldBe("The field shows something else");
        await ModelWasAskedAsync(1);
    }

    // The first field is still what the step used, with all that is known about it.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Without_a_better_place_the_first_one_stays(int second)
    {
        AskedInTurn(
            Points(1, sure: true, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list")),
            Points(second, sure: true, new PlaceOption("the filter", "filter the list")));

        var step = await StepAsync("type \"cats\" into the box");

        step.Outcome.ShouldBe(StepOutcome.Done);
        step.Message.ShouldBe("typed into field \"Search\" (element 1)");
        step.Found!.ShouldHaveSingleItem().Element!.Id.ShouldBe(1);
        CheckOf(step).Text.ShouldBe("The field shows something else");
        await _adapter.Received(1).TypeAsync(Arg.Any<ActionTarget>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // The site the test is about, when the page is on another one.

    private static readonly TestSite Wikipedia = new("wikipedia.org");

    [Fact]
    public async Task A_test_that_leaves_the_site_goes_on()
    {
        Shows("Page", Site("google.com").Elements);

        var result = await RunAsync(["press tab", "expect title contains \"Page\""], "Google Chrome", site: Wikipedia);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.ShouldAllBe(s => PageOf(s) == new StepPart(StepPartKind.Page, PartState.NotSure, "google.com, not wikipedia.org"));
        result.Steps.ShouldAllBe(s => !s.Message.Contains("VERA is on", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("en.wikipedia.org", "Page", "en.wikipedia.org")]
    [InlineData(null, "Cats", "Cats")]
    public async Task On_the_site_or_not_sure_where_the_page_part_is_as_before(string? host, string title, string page)
    {
        Shows(title, host is null ? [Window, SearchButton] : Site(host).Elements);

        var step = (await RunAsync(["click the cart"], "Google Chrome", site: Wikipedia)).Steps.ShouldHaveSingleItem();

        PageOf(step).ShouldBe(new StepPart(StepPartKind.Page, PartState.Done, page));
        step.Message.ShouldBe("I can't find \"the cart\" on this screen. There is no such element.");
    }

    [Theory]
    [InlineData("click the cart", StepOutcome.NotDone, "I can't find \"the cart\" on this screen. There is no such element. VERA is on google.com, not on wikipedia.org.")]
    [InlineData("expect the cart", StepOutcome.CheckFailed, "I can't find \"the cart\" on this screen. There is no such element. VERA is on google.com, not on wikipedia.org.")]
    public async Task A_step_that_fails_elsewhere_says_where(string line, StepOutcome outcome, string message)
    {
        Shows("Page", Site("google.com").Elements);

        var step = (await RunAsync([line], "Google Chrome", site: Wikipedia)).Steps.ShouldHaveSingleItem();

        step.Outcome.ShouldBe(outcome);
        step.Message.ShouldBe(message);
        Told().ShouldNotContain("VERA is on");
    }

    [Fact]
    public async Task Where_it_is_goes_with_the_step_that_changed_nothing()
    {
        Shows("Page", Site("google.com").Elements);

        var result = await RunAsync(["press tab", "click the cart"], "Google Chrome", site: Wikipedia);

        result.Steps[1].Message.ShouldBe(
            "I can't find \"the cart\" on this screen. There is no such element. Step 1 didn't seem to change anything. VERA is on google.com, not on wikipedia.org.");
    }

    // Where the step ended counts, not where it started.
    [Fact]
    public async Task A_page_that_went_elsewhere_while_a_step_waited_is_told()
    {
        ShowsInTurn(reading => reading == 1 ? Site("wikipedia.org") : Site("google.com"));

        var step = (await RunAsync(["expect title contains \"Cats\""], "Google Chrome", wait: Quick, site: Wikipedia)).Steps.ShouldHaveSingleItem();

        PageOf(step).Text.ShouldBe("wikipedia.org");
        step.Message.ShouldEndWith(" VERA is on google.com, not on wikipedia.org.");
    }

    [Fact]
    public async Task A_site_at_another_address_is_the_right_one()
    {
        Shows("Mail - Ana - Outlook - Google Chrome", Site("outlook.live.com").Elements);

        var step = (await RunAsync(["click the cart"], "Google Chrome", site: new TestSite("outlook.com"))).Steps.ShouldHaveSingleItem();

        PageOf(step).ShouldBe(new StepPart(StepPartKind.Page, PartState.Done, "outlook.live.com"));
        step.Message.ShouldNotContain("VERA is on");
    }

    // It may be the site's own warning, which the tester wants to click through.
    [Fact]
    public async Task A_warning_page_isnt_another_place()
    {
        Shows("Privacy error - Google Chrome", Browsers("chrome-error://chromewebdata/"));

        var step = (await RunAsync(["click the cart"], "Google Chrome", site: Wikipedia)).Steps.ShouldHaveSingleItem();

        PageOf(step).ShouldBe(new StepPart(StepPartKind.Page, PartState.Done, "Privacy error - Google Chrome"));
        step.Message.ShouldNotContain("VERA is on");
    }

    // One misread letter makes another site of it: enough for "not sure", not for a sentence that says where VERA is.
    [Fact]
    public async Task A_site_read_off_a_picture_is_only_in_the_page_part()
    {
        Shows("Cat - Google Chrome", Window, ReadLine("en.wikipedla.org"));

        var step = (await RunAsync(["expect title contains \"Dog\""], "Google Chrome", site: Wikipedia)).Steps.ShouldHaveSingleItem();

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        PageOf(step).ShouldBe(new StepPart(StepPartKind.Page, PartState.NotSure, "en.wikipedla.org, not wikipedia.org"));
        step.Message.ShouldNotContain("VERA is on");
    }

    // Enter was never pressed, so only this message can say where the browser is.
    [Fact]
    public async Task An_address_that_couldnt_be_typed_says_where_the_browser_is()
    {
        Shows("Page", Site("google.com").Elements);

        var step = (await RunAsync(["type \"wikipedia.org\" into the cart"], "Google Chrome", site: Wikipedia)).Steps.ShouldHaveSingleItem();

        PageOf(step).ShouldBe(new StepPart(StepPartKind.Page, PartState.Done, "google.com"));
        step.Message.ShouldBe("I can't find \"the cart\" on this screen. There is no such element. VERA is on google.com, not on wikipedia.org.");
    }

    [Theory]
    [InlineData("chrome-error://chromewebdata/", "example.com - Google Chrome", "an error page")]
    [InlineData("chrome://newtab/", "New Tab - Google Chrome", "an empty page")]
    [InlineData("about:blank", "about:blank - Google Chrome", "an empty page")]
    [InlineData("chrome://settings/", "Settings - Google Chrome", "Settings")]
    public async Task A_page_that_is_no_site_has_no_address_to_show(string address, string title, string shown)
    {
        Shows(title, Browsers(address));

        var step = (await RunAsync(["click the cart"], "Google Chrome", site: Wikipedia)).Steps.ShouldHaveSingleItem();

        PageOf(step).ShouldBe(new StepPart(StepPartKind.Page, PartState.NotSure, $"{shown}, not wikipedia.org"));
        step.Message.ShouldEndWith($" VERA is on {shown}, not on wikipedia.org.");
    }

    [Fact]
    public async Task The_steps_that_go_to_the_site_start_somewhere_else()
    {
        Goes(from: Site("google.com"), OnceTyped("google.com"), OnceTyped("google.com"));

        var result = await RunAsync(ToWikipedia, "Google Chrome", wait: Quick, site: Wikipedia);

        result.Steps.Select(PageOf).ShouldBe([new(StepPartKind.Page, PartState.Done, "start.example"), new(StepPartKind.Page, PartState.Done, "google.com")]);
        result.Steps[1].Message.ShouldBe("VERA couldn't get to wikipedia.org. It is still on google.com.");
    }

    [Fact]
    public async Task Without_parts_the_site_does_nothing()
    {
        Shows("Page", Site("google.com").Elements);

        var step = (await RunAsync(["click the cart"], "Google Chrome", parts: false, site: Wikipedia)).Steps.ShouldHaveSingleItem();

        step.Parts.ShouldBeNull();
        step.Message.ShouldBe("I can't find \"the cart\" on this screen. There is no such element.");
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private async Task<StepResult> StepAsync(string line, string app = "Shop", Func<string, Task<bool>>? approveRisky = null) =>
        (await RunAsync([line], app, approveRisky)).Steps.ShouldHaveSingleItem();

    private async Task<IReadOnlyList<StepPart>> PartsAsync(string line, string app = "Shop", Func<string, Task<bool>>? approveRisky = null) =>
        (await StepAsync(line, app, approveRisky)).Parts.ShouldNotBeNull();

    // No pause, and no waiting unless a test asks for it: each step reads once.
    private Task<StepRunResult> RunAsync(
        string[] lines, string app = "Shop", Func<string, Task<bool>>? approveRisky = null, SecretTrail? trail = null, TimeSpan? wait = null, bool parts = true,
        ITextReader? textReader = null, ReplaySource? replay = null, int stepsBefore = 0, CancellationToken? ct = null, TestSite? site = null, string? memory = null, TimeSpan? secondLook = null) =>
        new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, wait ?? TimeSpan.Zero, trail: trail, textReader: textReader, memoryDirectory: memory, knowledge: UiKnowledge.Default, secondLook: secondLook)
            .RunAsync(1234, "Shop", [.. lines.Select(l => StepParser.Parse(l)!)], approveRisky, null, new Tells<StepActivity>(_activities.Add), ct ?? Ct, appName: app, replay: replay, parts: parts, stepsBefore: stepsBefore, site: site);

    // Every part's text that was ever reported.
    private string Told() => string.Join('\n', _activities.SelectMany(a => a.Parts ?? []).Select(p => p.Text));

    private static UiElement ReadLine(string text) =>
        new(1, VisionRoles.ReadText, text, new ScreenRect(110, 110, 80, 16), true, $"ReadText:{text}", text, ElementSource.Vision);

    // A box the model drew, with the text it saw in it as its name.
    private static UiElement Drawn(int id, string role, string name) =>
        DrawnBoxWindow.Box(role, name, new ScreenRect(110, 80 + (30 * id), 200, 20)) with { Id = id, Value = name };

    // How "press enter" went, after the address was typed into the address bar.
    private async Task<StepResult> EnterAsync(TimeSpan wait, string typed = "wikipedia.org")
    {
        var result = await RunAsync([$"type \"{typed}\" into the address bar", "press enter"], "Google Chrome", wait: wait);
        result.Steps.Count.ShouldBe(2);
        return result.Steps[1];
    }

    // The new tab the address is typed into, once it is typed, and at each reading after enter; the last one stays. Before that another site is open.
    private void Goes(ScreenState from, ScreenState typed, params ScreenState[] after)
    {
        var (hasTab, wasTyped, wasEntered, readings) = (false, false, false, 0);
        _adapter.PressKeyAsync("ctrl+t", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(hasTab = true));
        _adapter.TypeAsync(Arg.Any<ActionTarget>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(wasTyped = true));
        _adapter.TypeAtFocusAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(wasTyped = true));
        _adapter.PressKeyAsync("enter", Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(wasEntered = true));
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => wasEntered ? after[Math.Min(readings++, after.Length - 1)] : wasTyped ? typed : hasTab ? from : Site("start.example", title: "Elsewhere"));
    }

    // The window at first, after the first enter, and after the second one; and what was pressed or typed without a field.
    private void SearchesFirst(List<string> keyboard, ScreenState from, ScreenState searched, ScreenState opened)
    {
        // A page says its own address only when the system lists it.
        ScreenState PictureOr(ScreenState tab) => from.Elements[1].Source == ElementSource.Vision ? Unsaid(tab.Elements[1].Value!, tab.WindowTitle, picture: true) : tab;
        _adapter.TypeAtFocusAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            keyboard.Add(call.ArgAt<string>(0));
            return Task.CompletedTask;
        });
        _adapter.PressKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            keyboard.Add(call.ArgAt<string>(0));
            return Task.CompletedTask;
        });
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => keyboard.Count(k => k == "enter") switch
        {
            0 => from,
            1 when keyboard.IndexOf("ctrl+t") is >= 0 and var tab => PictureOr(EmptyTab(keyboard.ElementAtOrDefault(tab + 1) ?? "")),
            1 => searched,
            _ => opened,
        });
    }

    // A browser that says the page's own address, as on Windows. Without one the page isn't listed yet, and the bar shows what was typed.
    private static ScreenState Site(string? host, string? bar = null, string title = "Page")
    {
        UiElement[] all =
        [
            Window, Bar(bar ?? host ?? "wikipedia.org"),
            new(2, "Edit", "Find", new ScreenRect(150, 200, 200, 20), true, "find", ""),
            new(3, "Document", "Page", new ScreenRect(100, 140, 400, 250), true, "page", $"https://{host}/a?token=1"),
        ];
        return State(title, host is null ? all[..2] : all);
    }

    // A page of the browser's own, at this address.
    private static UiElement[] Browsers(string address, string bar = "") =>
        [Window, Bar(bar), new(3, "Document", "Page", new ScreenRect(100, 140, 400, 250), true, "page", address)];

    private static ScreenState OwnPage(string address, string title, string bar = "") => State(title, Browsers(address, bar));

    private static ScreenState OnceTyped(string host, string typed = "wikipedia.org") => Site(host, typed);

    // A browser where only the address bar has the address: on macOS, or on a picture.
    private static ScreenState Unsaid(string bar, string title, bool picture = false, params string[] onPage)
    {
        var source = picture ? ElementSource.Vision : ElementSource.UiTree;
        List<UiElement> elements = [Window, Bar(bar) with { Source = source, Value = picture ? null : bar }, new(2, "Edit", "Find", new ScreenRect(150, 200, 200, 20), true, "find", "", source)];
        if (picture)
        {
            elements.Add(new(3, VisionRoles.ReadText, bar, new ScreenRect(155, 112, 90, 16), true, $"vision:{bar}", bar, source));
        }

        elements.AddRange((onPage is [] ? ["Images"] : onPage).Select((text, i) => new UiElement(
            elements.Count + i, picture ? VisionRoles.ReadText : "Hyperlink", text, new ScreenRect(150, 240 + (30 * i), 120, 16), true, text, text, source)));
        return State(title, [.. elements]);
    }

    // A site that is being built runs on the tester's own computer.
    [Theory]
    [InlineData("localhost:3000/deep/page", "The page didn't change")]
    [InlineData("google.com", "Opened localhost")]
    public async Task A_site_on_this_computer_is_a_site_too(string from, string check)
    {
        ScreenState At(string address, string bar) => State(address == "google.com" ? "Google" : "Shop", Browsers($"http://{address}", bar));
        Goes(from: At(from, from), At(from, "localhost:3000"), At("localhost:3000/deep/page", "localhost:3000/deep/page"));

        CheckOf(await EnterAsync(Quick, "localhost:3000")).Text.ShouldBe(check);
    }

    private static UiElement Bar(string address) => new(1, "Edit", "Address", new ScreenRect(150, 110, 200, 20), true, "bar", address);

    // A browser with tabs: what is open first, and what a new tab shows with this text in its address bar. Returns every key and text in turn.
    private List<string> Tabs(ScreenState open, Func<string, ScreenState> tab)
    {
        var (keyboard, inBar) = (new List<string>(), (string?)null);
        _adapter.PressKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            keyboard.Add(call.ArgAt<string>(0));
            inBar = keyboard[^1] == "ctrl+t" ? "" : inBar;
            return Task.CompletedTask;
        });
        _adapter.TypeAtFocusAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            keyboard.Add($"\"{inBar = call.ArgAt<string>(0)}\"");
            return Task.CompletedTask;
        });
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => inBar is null ? open : tab(inBar));
        return keyboard;
    }

    // The same on a picture, where the address bar is only a line that is read; what is read in it may not be quite what was typed.
    private List<string> PictureTabs(string open, Func<string, string>? reads = null)
    {
        _adapter = OnPicture().Adapter;
        return Tabs(Unsaid(open, "Page", picture: true), typed => Unsaid(reads?.Invoke(typed) ?? typed, "New Tab", picture: true));
    }

    private static ScreenState EmptyTab(string bar) => OwnPage("chrome://newtab/", "New Tab - Google Chrome", bar);

    private void Shows(string title, IReadOnlyList<UiElement> elements) => Shows(title, [.. elements]);

    private void Shows(string title, params UiElement[] elements) =>
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(State(title, elements));

    // What each reading shows, counted from 1.
    private void ShowsInTurn(Func<int, ScreenState> reading)
    {
        var readings = 0;
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => reading(++readings));
    }

    private static ScreenState State(string title, params UiElement[] elements) => new(title, elements, ReadOnlyMemory<byte>.Empty, []);

    // A white window, with a black box in it.
    private static byte[] PictureWith(ScreenRect? box)
    {
        using var bitmap = new SKBitmap(Window.Bounds.Width, Window.Bounds.Height);
        bitmap.Erase(SKColors.White);
        if (box is not null)
        {
            using var canvas = new SKCanvas(bitmap);
            using var black = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(box.X, box.Y, box.Width, box.Height, black);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static byte[] Picture(int grey)
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(new SKColor((byte)grey, (byte)grey, (byte)grey));
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static StepPart PageOf(StepResult step) => step.Parts!.Single(p => p.Kind == StepPartKind.Page);

    private static StepPart FindOf(StepResult step) => step.Parts!.Single(p => p.Kind == StepPartKind.Find);

    private static StepPart CheckOf(StepResult step) => step.Parts!.Single(p => p.Kind == StepPartKind.Check);

    private async Task ModelWasAskedAsync(int times) =>
        await _llm.Received(times).DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());

    // Read with OCR: the model is only asked where one element is.
    private async Task ModelLocatedAsync(int times)
    {
        if (_adapter is ILocatingAdapter locating)
        {
            await locating.ReceivedWithAnyArgs(times).LocateAsync(default!, default, default, default, Ct);
        }
    }

    private static DrawnBoxWindow OnPicture() => new(Window.Bounds);

    // The model's answers in turn, and what it was asked.
    private List<TestTask> AskedInTurn(params AgentAction[] answers)
    {
        var asked = new List<TestTask>();
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            asked.Add(call.ArgAt<TestTask>(0));
            return answers[Math.Min(asked.Count, answers.Length) - 1];
        });
        return asked;
    }

    // The model isn't sure about the search box of the shop, or gives this first answer; then it is asked again.
    private void SecondLook(Func<CancellationToken, Task<AgentAction>> second, AgentAction? first = null)
    {
        first ??= Points(1, sure: false, new PlaceOption("the search box", "search the shop"), new PlaceOption("the filter", "filter the list"));
        var asked = 0;
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(call => ++asked == 1 ? Task.FromResult(first) : second(call.ArgAt<CancellationToken>(3)));
        Shows("Shop", Window, SearchBox, SearchButton, Filter);
    }

    // The model points at an element after it compared these places; the first one is its choice.
    private static AgentAction Points(int id, bool sure, params PlaceOption[] places) =>
        new(AgentActionType.Click, ActionTarget.Element(id), null, "Found it") { Compared = new ComparedPlaces(places, 0, sure) };

    // The shop with a filter; what is typed shows only in this field, as this text.
    private void TypingShows(int id, string text)
    {
        UiElement[] elements = [Window, SearchBox, SearchButton, Filter];
        Shows("Shop", elements);
        _adapter.TypeAsync(ActionTarget.Element(id), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Shows("Shop", [.. elements.Select(e => e.Id == id ? e with { Value = text } : e)]);
            return Task.CompletedTask;
        });
    }

    private async Task WasRead(int times) => await _adapter.Received(times).GetScreenStateAsync(Arg.Any<CancellationToken>());

    // The runner's advice comes on the lines after the description.
    private void ModelPoints(string description, int id) =>
        _llm.DecideNextActionAsync(
                Arg.Is<TestTask>(t => t.Description == $"Click {description}" || t.Description.StartsWith($"Click {description}\n", StringComparison.Ordinal)),
                Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(id), null, "Found it"));

    private sealed class Tells<T>(Action<T> tell) : IProgress<T>
    {
        public void Report(T value) => tell(value);
    }
}
