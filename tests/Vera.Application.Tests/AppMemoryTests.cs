using SkiaSharp;

using Vera.Core;
using Vera.Knowledge;
using Vera.Replay;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>After a run passes, VERA remembers which element each step used, and tries it before asking the AI the next time (#37).</summary>
public sealed class AppMemoryTests : IDisposable
{
    private static readonly UiElement Window = new(0, "Window", "Shop - cats", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement SearchBox = new(1, "Edit", "Search", new ScreenRect(110, 110, 200, 20), true, "q", "");
    private static readonly UiElement SearchButton = new(2, "Button", "Search", new ScreenRect(320, 110, 60, 20), true, "go");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vera-memory-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();

    public AppMemoryTests()
    {
        ScreenShows(Window, SearchBox, SearchButton);
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "There is no such element."));
        ModelPoints("the search button", 2);
        _secrets.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Memory => Path.Combine(_root, "memory");

    [Theory]
    [InlineData("Notes", "Shopping list", "Notes")]
    [InlineData("Opera", "Inbox (3) - Gmail - Opera", "Opera - Gmail")]
    [InlineData("Google Chrome", "Inbox (12) - someone@example.com - Gmail - Google Chrome", "Google Chrome - Gmail")]
    [InlineData("Google Chrome", "Pull requests · luk0111/VERA · GitHub - Google Chrome", "Google Chrome - GitHub")]
    [InlineData("msedge", "Inbox (3) - Gmail - Microsoft\u200b Edge", "msedge - Gmail")]
    [InlineData("Safari", "Wikipedia, the free encyclopedia", "Safari - Wikipedia, the free encyclopedia")]
    [InlineData("vivaldi.exe", "Inbox - Gmail - Vivaldi", "vivaldi.exe - Gmail")]
    [InlineData("vivaldi.exe", "Vivaldi", null)]
    [InlineData("Firefox", "Mozilla Firefox", null)]
    [InlineData("Safari", "", null)]
    public void Memory_is_kept_per_app_and_per_site_in_browsers(string app, string title, string? key) =>
        AppMemory.Key(app, UiKnowledge.Default.WithoutBrowser(title), UiKnowledge.Default.IsBrowser(app)).ShouldBe(key);

    [Fact]
    public async Task A_passed_run_is_remembered_and_the_next_run_does_not_ask_the_AI()
    {
        await RunAsync("click the search button");
        _llm.ClearReceivedCalls();

        var again = await RunAsync("click  The Search Button");

        again.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(0);
        again.Steps[0].Found!.ShouldHaveSingleItem().FromMemory.ShouldBeTrue();
        await _adapter.Received(2).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_run_that_did_not_pass_is_not_remembered()
    {
        await RunAsync("click the search button", "expect the saved message");
        _llm.ClearReceivedCalls();

        await RunAsync("click the search button");

        await ModelWasAsked(1);
    }

    [Fact]
    public async Task When_the_remembered_element_is_gone_the_AI_is_asked_and_its_pick_remembered()
    {
        await RunAsync("click the search button");
        var other = new UiElement(4, "Button", "Find", new ScreenRect(320, 140, 60, 20), true, "find");
        ScreenShows(Window, SearchBox, other);
        ModelPoints("the search button", 4);
        _llm.ClearReceivedCalls();

        var moved = await RunAsync("click the search button");
        await RunAsync("click the search button");

        moved.Steps[0].Found!.ShouldHaveSingleItem().FromMemory.ShouldBeFalse();
        await ModelWasAsked(1);
        await _adapter.Received(2).ClickAsync(ActionTarget.Element(4), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Text_VERA_read_on_the_screen_is_never_remembered()
    {
        var line = new UiElement(9, TextLines.Role, "Item added to cart.", new ScreenRect(110, 200, 200, 20), true, "text:1", Source: ElementSource.Vision);
        ScreenShows(Window, SearchBox, SearchButton, line);
        ModelPoints("the cart message", 9);

        await RunAsync("expect the cart message");

        File.Exists(Path.Combine(Memory, "Shop.json")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_browser_window_without_a_site_name_is_not_remembered()
    {
        ScreenShows(Window with { Name = "Safari" }, SearchBox, SearchButton);

        await RunAsync("click the search button", app: "Safari", title: "Safari");

        Directory.Exists(Memory).ShouldBeFalse();
    }

    // The browser was picked on one page; the steps ran on another site. Memory goes by the page each element was found on.
    [Fact]
    public async Task In_a_browser_memory_goes_by_the_site_the_step_was_on_not_the_one_picked()
    {
        ScreenShows(Window with { Name = "Inbox (3) - Gmail - Opera" }, SearchBox, SearchButton);
        await RunAsync("click the search button", app: "Opera", title: "Start - Opera");
        ScreenShows(Window with { Name = "Cats - Shop - Opera" }, SearchBox, SearchButton);
        _llm.ClearReceivedCalls();

        await RunAsync("click the search button", app: "Opera", title: "Start - Opera");

        await ModelWasAsked(1);
        File.Exists(Path.Combine(Memory, "Opera - Gmail.json")).ShouldBeTrue();
        File.Exists(Path.Combine(Memory, "Opera - Start.json")).ShouldBeFalse();
    }

    // After a password is typed, the app may show it in a name or the title; it must not reach the run record or a memory file.
    [Fact]
    public async Task A_typed_secret_reaches_neither_the_record_nor_the_memory()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("hunterSecret");
        ModelPoints("the search box", 1);
        ScreenShows(Window with { Name = "Start - Opera" }, SearchBox, SearchButton);
        _adapter.When(a => a.TypeAsync(Arg.Any<ActionTarget>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(_ => ScreenShows(Window with { Name = "Results for hunterSecret - Opera" }, SearchBox, SearchButton with { Name = "Search hunterSecret" }));

        var result = await RunAsync("type \"{{secret:pw}}\" into the search box", "click the search button", app: "Opera", title: "Start - Opera");

        result.Verdict.ShouldBe(Verdict.Passed);
        (await File.ReadAllTextAsync(Path.Combine(result.Folder, RunRecordFile.Name), Ct)).ShouldNotContain("hunterSecret");
        Directory.GetFiles(Memory).ShouldNotBeEmpty();
        foreach (var file in Directory.GetFiles(Memory))
        {
            file.ShouldNotContain("hunterSecret");
            (await File.ReadAllTextAsync(file, Ct)).ShouldNotContain("hunterSecret");
        }
    }

    [Fact]
    public async Task A_replay_neither_uses_nor_fills_the_memory()
    {
        var first = await RunAsync("click the search button");
        Directory.Delete(Memory, recursive: true);

        var source = ReplaySource.Load(first.Folder);
        await NewRunner().RunAsync(1234, "Shop - cats", source.Steps, null, null, null, Ct, appName: "Shop", replay: source);

        Directory.Exists(Memory).ShouldBeFalse();
    }

    // Earlier versions also remembered places where nothing happened, and nobody can tell which ones.
    [Fact]
    public void A_file_from_an_earlier_version_opens_empty()
    {
        var button = new ElementRecord("Button", "Search", "go", 0, 320, 110, 60, 20);
        var memory = AppMemory.Open(Memory, "Shop", "Shop", isBrowser: false).ShouldNotBeNull();
        memory.Remember("the search button", button);
        memory.Save();
        var file = Path.Combine(Memory, "Shop.json");
        AppMemory.Open(Memory, "Shop", "Shop", isBrowser: false)!.Find("the search button").ShouldBe(button);

        File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(file), "\\s*\"version\": \\d+,?", ""));

        AppMemory.Open(Memory, "Shop", "Shop", isBrowser: false)!.Find("the search button").ShouldBeNull();
    }

    [Fact]
    public void What_was_forgotten_is_asked_about_again()
    {
        var memory = AppMemory.Open(Memory, "Shop", "Shop", isBrowser: false).ShouldNotBeNull();
        memory.Remember("the search button", new ElementRecord("Button", "Search", "go", 0, 320, 110, 60, 20));

        memory.Forget("The  search button").ShouldBeTrue();

        memory.Find("the search button").ShouldBeNull();
        memory.Forget("the search button").ShouldBeFalse();
    }

    // A remembered box is only a place: put back without looking, a click could land on whatever is there now. The model is asked, as without memory.
    [Fact]
    public async Task A_remembered_box_is_not_clicked_without_looking()
    {
        var first = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        first.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
        (await LocatingRunAsync(first.Adapter)).Verdict.ShouldBe(Verdict.Passed);
        var gone = new DrawnBoxWindow(new ScreenRect(150, 120, 400, 300));

        var again = await LocatingRunAsync(gone.Adapter);

        again.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        gone.Remembered.ShouldBeEmpty();
        await gone.Adapter.Received().LocateAsync("the delete icon", LocateCare.Act, false, Arg.Any<CancellationToken>());
        await gone.Adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task A_remembered_box_is_found_again_by_the_model()
    {
        var first = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        first.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
        (await LocatingRunAsync(first.Adapter)).Verdict.ShouldBe(Verdict.Passed);
        var moved = new DrawnBoxWindow(new ScreenRect(150, 120, 400, 300));
        moved.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(350, 140, 20, 20)));

        var again = await LocatingRunAsync(moved.Adapter);

        again.Verdict.ShouldBe(Verdict.Passed);
        again.Steps[0].Found!.ShouldHaveSingleItem().FromMemory.ShouldBeFalse();
        moved.Remembered.ShouldBeEmpty();
        await moved.Adapter.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // A check looks at the screen: a remembered box is not put back for it, or an icon that went away would still be "shown".
    [Fact]
    public async Task A_check_for_a_remembered_box_that_is_gone_does_not_pass()
    {
        var first = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        first.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
        (await LocatingRunAsync(first.Adapter)).Verdict.ShouldBe(Verdict.Passed);
        var empty = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));

        var again = await LocatingRunAsync(empty.Adapter, "expect the delete icon");

        again.Verdict.ShouldBe(Verdict.Failed);
        again.Steps[0].Outcome.ShouldBe(StepOutcome.CheckFailed);
        empty.Remembered.ShouldBeEmpty();
        await empty.Adapter.Received().LocateAsync("the delete icon", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_remembered_box_that_went_away_is_gone()
    {
        var first = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        first.Draws("delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
        (await LocatingRunAsync(first.Adapter, "click delete icon")).Verdict.ShouldBe(Verdict.Passed);
        var empty = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));

        var again = await LocatingRunAsync(empty.Adapter, "expect no delete icon");

        again.Verdict.ShouldBe(Verdict.Passed);
        again.Steps[0].Outcome.ShouldBe(StepOutcome.Done);
        empty.Remembered.ShouldBeEmpty();
        await empty.Adapter.Received().LocateAsync("delete icon", LocateCare.MustBeGone, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    private Task<StepRunResult> LocatingRunAsync(IAppAdapter adapter, string line = "click the delete icon") =>
        new StepRunner(_ => adapter, _llm, _secrets, Path.Combine(_root, "runs"), TimeSpan.Zero, TimeSpan.Zero, memoryDirectory: Memory, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop - cats", [StepParser.Parse(line)!], null, null, null, Ct, appName: "Shop");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private StepRunner NewRunner() => new(_ => _adapter, _llm, _secrets, Path.Combine(_root, "runs"), TimeSpan.Zero, TimeSpan.Zero, memoryDirectory: Memory);

    private Task<StepRunResult> RunAsync(string line, string? line2 = null, string app = "Shop", string title = "Shop - cats") =>
        NewRunner().RunAsync(1234, title, [.. new[] { line, line2 }.OfType<string>().Select(l => StepParser.Parse(l)!)], null, null, null, Ct, appName: app);

    private Task<AgentAction> ModelWasAsked(int times) =>
        _llm.Received(times).DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());

    private void ModelPoints(string description, int id) =>
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == $"Click {description}"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(id), null, "Found it"));

    private void ScreenShows(params UiElement[] elements)
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState(elements[0].Name, elements, png.ToArray(), []));
    }
}
