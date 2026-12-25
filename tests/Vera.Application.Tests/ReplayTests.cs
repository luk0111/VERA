using SkiaSharp;

using Vera.Core;
using Vera.Replay;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>A saved run played again: actions go to the recorded elements without the AI; a check with nothing recorded asks it once (#145).</summary>
public sealed class ReplayTests : IDisposable
{
    private static readonly UiElement Window = new(0, "Window", "Shop - cats", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement SearchBox = new(1, "Edit", "Search", new ScreenRect(110, 110, 200, 20), true, "q", "");
    private static readonly UiElement SearchButton = new(2, "Button", "Search", new ScreenRect(320, 110, 60, 20), true, "go");

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-replay-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();

    public ReplayTests()
    {
        ScreenShows(Window, SearchBox, SearchButton);
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "There is no such element."));
        ModelPoints("the search box", 1);
        ModelPoints("the search button", 2);
        _secrets.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Replayed_actions_go_to_the_recorded_elements_without_the_AI()
    {
        var first = await RunAsync("type \"cats\" into the search box", "click the search button");
        _llm.ClearReceivedCalls();
        _adapter.ClearReceivedCalls();

        var replay = await ReplayAsync(first);

        replay.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(0);
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "cats", Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // The app numbers its elements anew each time, and the button may have moved a little.
    [Fact]
    public async Task A_recorded_element_is_found_by_what_it_is_not_its_number()
    {
        var first = await RunAsync("click the search button");
        var moved = SearchButton with { Id = 7, Bounds = new ScreenRect(330, 112, 60, 20) };
        ScreenShows(Window, SearchBox, new UiElement(5, "Button", "Clear", new ScreenRect(400, 110, 40, 20), true, "clear"), moved);

        await ReplayAsync(first);

        await _adapter.Received(1).ClickAsync(ActionTarget.Element(7), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_missing_element_stops_the_replay_and_says_which()
    {
        var first = await RunAsync("click the search button");
        _llm.ClearReceivedCalls();
        ScreenShows(Window, SearchBox);

        var replay = await ReplayAsync(first);

        replay.Verdict.ShouldBe(Verdict.Inconclusive);
        replay.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        replay.Steps[0].Message.ShouldBe("I can't find \"the search button\" on this screen. The button \"Search\" the first run used isn't there.");
        await ModelWasAsked(0);
    }

    // The check failed, so nothing was recorded for it: only it asks the AI, once. The replay stops at it, like the first run.
    [Fact]
    public async Task A_failed_check_asks_the_AI_once_and_the_replay_stops_there()
    {
        var first = await RunAsync("click the search button", "expect the saved message", "click the search box");
        first.Verdict.ShouldBe(Verdict.Failed);
        _llm.ClearReceivedCalls();

        var replay = await ReplayAsync(first);

        replay.Steps.Count.ShouldBe(2);
        replay.Steps[1].Outcome.ShouldBe(StepOutcome.CheckFailed);
        await ModelWasAsked(1);
        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Description == "Click the saved message"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_passed_check_is_checked_against_its_recorded_element()
    {
        ModelPoints("the results", 2);
        var first = await RunAsync("expect the results");
        _llm.ClearReceivedCalls();

        var replay = await ReplayAsync(first);

        replay.Verdict.ShouldBe(Verdict.Passed);
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task An_action_the_first_run_found_nothing_for_is_not_guessed()
    {
        var first = await RunAsync("click the missing thing");
        _llm.ClearReceivedCalls();

        var replay = await ReplayAsync(first);

        replay.Steps[0].Outcome.ShouldBe(StepOutcome.NotDone);
        replay.Steps[0].Message.ShouldBe("The first run found nothing for \"the missing thing\", so there is nothing to replay without the AI.");
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task A_replay_saves_its_own_record_that_points_at_the_first_run()
    {
        var first = await RunAsync("click the search button");

        var replay = await ReplayAsync(first);

        replay.Folder.ShouldNotBe(first.Folder);
        RunRecordFile.Load(replay.Folder).ReplayOf.ShouldBe(Path.GetFileName(first.Folder));
    }

    // /replay lists the app's own runs, newest first; replays, runs stopped before their first step and runs it can't read are left out.
    [Fact]
    public void The_apps_runs_are_listed_newest_first()
    {
        Save("20261212-090000", "Shop", replayOf: null);
        Save("20261212-100000", "Shop", replayOf: null);
        Save("20261212-100500", "Shop", replayOf: "20261212-100000");
        Save("20261212-110000", "Notes", replayOf: null);
        RunRecordFile.Save(Path.Combine(_output, "20261212-113000"), new RunRecord("Shop", "Title", DateTimeOffset.Now, "Inconclusive", [new StepRecord(1, "click the search button", null, null, [], null)]));
        Directory.CreateDirectory(Path.Combine(_output, "20261212-120000"));
        File.WriteAllText(Path.Combine(_output, "20261212-120000", RunRecordFile.Name), "not json");

        ReplaySource.List(_output, "Shop").Select(r => r.Name).ShouldBe(["20261212-100000", "20261212-090000"]);
        ReplaySource.List(Path.Combine(_output, "none"), "Shop").ShouldBeEmpty();
    }

    // A run of steps the AI proposed keeps VERA's never-do rules in its replays.
    [Fact]
    public async Task A_replay_remembers_whether_the_AI_proposed_the_steps()
    {
        var first = await NewRunner().RunAsync(1234, "Shop - cats", [StepParser.Parse("click the search button")!], null, null, null, Ct, proposedByVera: true, appName: "Shop");

        ReplaySource.Load(first.Folder).Record.ProposedByVera.ShouldBeTrue();
    }

    // The window moved between the runs: the box goes with it, and the model isn't asked where it is.
    [Fact]
    public async Task Replay_clicks_a_located_box_without_the_model_when_the_window_has_the_same_size()
    {
        var first = await LocatedRunAsync(new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300)));
        var again = new DrawnBoxWindow(new ScreenRect(150, 120, 400, 300));

        var replay = await ReplayAsync(first, again.Adapter);

        replay.Verdict.ShouldBe(Verdict.Passed);
        again.Remembered.ShouldHaveSingleItem().Bounds.ShouldBe(new ScreenRect(350, 140, 20, 20));
        await again.Adapter.Received(1).ClickAsync(ActionTarget.Element(1), ClickKind.Left, Arg.Any<CancellationToken>());
        await again.Adapter.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
        await ModelWasAsked(0);
    }

    // With Vision:Reading ModelList the model lists every element, boxes included: one it didn't list this time went away, and isn't clicked where it was.
    [Fact]
    public async Task Replay_doesnt_put_back_a_box_the_model_no_longer_lists()
    {
        var first = await LocatedRunAsync(new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300)));
        var listed = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300), DrawnBoxWindow.Box("Button", "Cart", new ScreenRect(400, 120, 40, 20)));
        listed.Adapter.CanLocate.Returns(false);

        var replay = await ReplayAsync(first, listed.Adapter);

        var step = replay.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("I can't find \"the delete icon\" on this screen. The button \"Delete\" the first run used isn't there.");
        listed.Remembered.ShouldBeEmpty();
        await listed.Adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        await ModelWasAsked(0);
    }

    [Fact]
    public async Task Replay_of_a_located_box_fails_when_the_window_size_changed()
    {
        var first = await LocatedRunAsync(new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300)));
        var bigger = new DrawnBoxWindow(new ScreenRect(100, 100, 500, 300));

        var replay = await ReplayAsync(first, bigger.Adapter);

        replay.Verdict.ShouldBe(Verdict.Inconclusive);
        var step = replay.Steps.ShouldHaveSingleItem();
        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("I can't find \"the delete icon\" on this screen. The window's size changed since the first run, so button \"Delete\" can't be found again without the AI.");
        await bigger.Adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        await bigger.Adapter.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
    }

    // Asking about a risky click reads the window again, and the drawn box isn't in the new reading: it is put back from the record, not looked for.
    [Fact]
    public async Task Replay_never_asks_the_model_to_follow_a_drawn_box()
    {
        var first = await LocatedRunAsync(new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300)));
        var again = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        var source = ReplaySource.Load(first.Folder);

        var replay = await NewRunner(again.Adapter)
            .RunAsync(1234, "Shop - cats", source.Steps, _ => Task.FromResult(true), null, null, Ct, appName: "Shop", replay: source);

        replay.Verdict.ShouldBe(Verdict.Passed);
        again.Remembered.Count.ShouldBe(2);
        await again.Adapter.DidNotReceiveWithAnyArgs().LocateAsync(default!, default, default, Ct);
        await again.Adapter.Received(1).ClickAsync(Arg.Any<ActionTarget>(), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // A check looks at the screen: the box the first run drew is not put back for it, or an icon that went away would still be "shown".
    [Fact]
    public async Task Replay_of_a_check_on_a_drawn_box_looks_again()
    {
        var window = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        window.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
        var first = await NewRunner(window.Adapter).RunAsync(1234, "Shop - cats", [StepParser.Parse("expect the delete icon")!], null, null, null, Ct, appName: "Shop");
        first.Verdict.ShouldBe(Verdict.Passed);
        var empty = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));

        var replay = await ReplayAsync(first, empty.Adapter);

        replay.Verdict.ShouldNotBe(Verdict.Passed);
        replay.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(StepOutcome.CheckFailed);
        empty.Remembered.ShouldBeEmpty();
        await empty.Adapter.Received().LocateAsync("the delete icon", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    private void Save(string name, string app, string? replayOf) =>
        RunRecordFile.Save(Path.Combine(_output, name), new RunRecord(app, "Title", DateTimeOffset.Now, "Failed", [new StepRecord(1, "click the search button", "Done", "ok", [], null)], replayOf));

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private StepRunner NewRunner() => new(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero);

    private StepRunner NewRunner(IAppAdapter adapter) => new(_ => adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision);

    // A run in Pure Computer Vision where the model drew the delete icon's box.
    private async Task<StepRunResult> LocatedRunAsync(DrawnBoxWindow window)
    {
        window.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));
        var first = await NewRunner(window.Adapter).RunAsync(1234, "Shop - cats", [StepParser.Parse("click the delete icon")!], null, null, null, Ct, appName: "Shop");
        first.Verdict.ShouldBe(Verdict.Passed);
        return first;
    }

    private Task<StepRunResult> ReplayAsync(StepRunResult first, IAppAdapter adapter)
    {
        var source = ReplaySource.Load(first.Folder);
        return NewRunner(adapter).RunAsync(1234, "Shop - cats", source.Steps, null, null, null, Ct, appName: "Shop", replay: source);
    }

    private Task<StepRunResult> RunAsync(params string[] lines) =>
        NewRunner().RunAsync(1234, "Shop - cats", [.. lines.Select(l => StepParser.Parse(l)!)], null, null, null, Ct, appName: "Shop");

    private Task<StepRunResult> ReplayAsync(StepRunResult first)
    {
        var source = ReplaySource.Load(first.Folder);
        return NewRunner().RunAsync(1234, "Shop - cats", source.Steps, null, null, null, Ct, appName: "Shop", replay: source);
    }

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
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", elements, png.ToArray(), []));
    }
}
