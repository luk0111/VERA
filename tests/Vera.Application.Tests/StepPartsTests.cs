using Vera.Core;
using Vera.Input;
using Vera.Knowledge;
using Vera.Llm;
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

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-parts-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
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
        _secrets.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
    }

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
            new(StepPartKind.Do, PartState.Done, "clicked")]);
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

        parts[^1].ShouldBe(new StepPart(StepPartKind.Do, PartState.Done, did));
        parts.ShouldAllBe(p => p.State == PartState.Done);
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
        step.Parts.ShouldBe([
            new(StepPartKind.Page, PartState.Done, "Shop"),
            new(StepPartKind.Find, PartState.Failed, step.Message),
            new(StepPartKind.Do, PartState.Waiting, "")]);
    }

    [Fact]
    public async Task What_isnt_found_by_scrolling_fails_the_find_part()
    {
        var step = await StepAsync("scroll down until the cart");

        step.Parts!.Select(p => p.State).ShouldBe([PartState.Done, PartState.Failed, PartState.Waiting]);
        step.Parts![1].Text.ShouldBe(step.Message);
        _activities.ShouldContain(a => a.Parts![2].State == PartState.Running && a.Parts[2].Text == "Scrolling…");
    }

    [Fact]
    public async Task A_window_that_cant_be_read_fails_the_page_part()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns<ScreenState>(_ => throw new InvalidOperationException("The app is closed."));

        (await PartsAsync("click the search button")).ShouldBe([
            new(StepPartKind.Page, PartState.Failed, "The app is closed."),
            new(StepPartKind.Find, PartState.Waiting, ""),
            new(StepPartKind.Do, PartState.Waiting, "")]);
    }

    [Fact]
    public async Task A_click_that_isnt_approved_fails_the_do_part()
    {
        var parts = await PartsAsync("click the delete button", approveRisky: _ => Task.FromResult(false));

        parts.Select(p => p.State).ShouldBe([PartState.Done, PartState.Done, PartState.Failed]);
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
    [InlineData("expect the cart", PartState.NotSure)]
    [InlineData("expect \"Cart\"", PartState.NotSure)]
    [InlineData("expect the cart contains \"1\"", PartState.NotSure)]
    [InlineData("expect no results", PartState.Done)]
    [InlineData("expect no \"Results\"", PartState.Done)]
    public async Task A_check_that_doesnt_hold_fails_the_check_part(string line, PartState find)
    {
        ModelPoints("results", 3);

        var step = await StepAsync(line);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Parts!.Select(p => p.State).ShouldBe([PartState.Done, find, PartState.Failed]);
        step.Parts![2].Text.ShouldBe(step.Message);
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

        // The message about the missing element comes from the model, which may repeat what it saw.
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description.StartsWith("Click the cart", StringComparison.Ordinal)), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "I only see hunter22."));

        await RunAsync(["type \"{{secret:login}}\" into the search box", "click the cart"], trail: trail);

        Told().ShouldContain("I only see ***.");
        Told().ShouldNotContain("hunter22");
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

        _activities[0].Parts!.Select(p => p.State).ShouldBe([PartState.Running, PartState.Waiting, PartState.Waiting]);
        _activities.ShouldContain(a => a.Phase == StepPhase.Finding
            && a.Parts![0].State == PartState.Done && a.Parts[1].State == PartState.Running && a.Parts[2].State == PartState.Waiting);
        _activities.ShouldContain(a => a.Phase == StepPhase.Acting && a.Parts![1].State == PartState.Done && a.Parts[2] == new StepPart(StepPartKind.Do, PartState.Running, "Clicking…"));
        _activities[^1].Parts![2].State.ShouldBe(PartState.Done);
    }

    [Fact]
    public async Task A_check_that_waits_for_the_text_has_found_its_element()
    {
        await RunAsync(["expect the search box contains \"dogs\""], wait: TimeSpan.FromMilliseconds(200));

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
        string[] lines, string app = "Shop", Func<string, Task<bool>>? approveRisky = null, SecretTrail? trail = null, TimeSpan? wait = null, bool parts = true) =>
        new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, wait ?? TimeSpan.Zero, trail: trail, knowledge: UiKnowledge.Default)
            .RunAsync(1234, "Shop", [.. lines.Select(l => StepParser.Parse(l)!)], approveRisky, null, new Tells<StepActivity>(_activities.Add), Ct, appName: app, parts: parts);

    // Every part's text that was ever reported.
    private string Told() => string.Join('\n', _activities.SelectMany(a => a.Parts ?? []).Select(p => p.Text));

    private static UiElement ReadLine(string text) =>
        new(1, VisionRoles.ReadText, text, new ScreenRect(110, 110, 80, 16), true, $"ReadText:{text}", text, ElementSource.Vision);

    private void Shows(string title, params UiElement[] elements) =>
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState(title, elements, ReadOnlyMemory<byte>.Empty, []));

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
