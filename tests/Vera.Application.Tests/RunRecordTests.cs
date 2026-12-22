using SkiaSharp;

using Vera.Core;
using Vera.Replay;

namespace Vera.Application.Tests;

/// <summary>Every steps run leaves a run.json next to its screenshots, so it can be replayed without the AI (#144).</summary>
public sealed class RunRecordTests : IDisposable
{
    private static readonly UiElement Window = new(0, "Window", "Shop - cats", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement SearchBox = new(1, "Edit", "Search", new ScreenRect(110, 110, 200, 20), true, "q", "");
    private static readonly UiElement SearchButton = new(2, "Button", "Search", new ScreenRect(320, 110, 60, 20), true, "go");

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-record-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();
    private readonly ISecretStore _secrets = Substitute.For<ISecretStore>();

    public RunRecordTests()
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [Window, SearchBox, SearchButton], png.ToArray(), []));
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Fail, null, null, "There is no such element."));
        ModelPoints("the search box", 1, "It's the field called Search");
        ModelPoints("the search button", 2, "The button next to the field");
        _secrets.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((string?)null);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_is_recorded_with_the_element_and_reason_of_each_step()
    {
        var result = await RunAsync("type \"cats\" into the search box", "click the search button");

        var record = RunRecordFile.Load(result.Folder);
        record.App.ShouldBe("Shop");
        record.WindowTitle.ShouldBe("Shop - cats");
        record.Verdict.ShouldBe("Passed");
        record.Steps.Select(s => s.Step).ShouldBe(["type \"cats\" into the search box", "click the search button"]);
        record.Steps.Select(s => s.Outcome).ShouldBe(["Done", "Done"]);
        var click = record.Steps[1].Found.ShouldHaveSingleItem();
        click.Description.ShouldBe("the search button");
        click.Reason.ShouldBe("The button next to the field");
        click.Element.ShouldBe(new ElementRecord("Button", "Search", "go", 1, 320, 110, 60, 20));
        record.Steps[1].Screenshot.ShouldBe("02.png");
    }

    // A failed or unfinished run keeps the steps it never reached, so a replay knows the whole run.
    [Fact]
    public async Task Steps_not_reached_are_kept_without_an_outcome()
    {
        var result = await RunAsync("click the missing thing", "click the search button");

        var record = RunRecordFile.Load(result.Folder);
        record.Verdict.ShouldBe("Inconclusive");
        record.Steps.Select(s => s.Outcome).ShouldBe(["NotDone", null]);
        var missing = record.Steps[0].Found.ShouldHaveSingleItem();
        missing.Element.ShouldBeNull();
        missing.Reason.ShouldBe("There is no such element.");
        record.Steps[1].Found.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_typed_secret_is_kept_as_its_placeholder()
    {
        _secrets.GetAsync("pw", Arg.Any<CancellationToken>()).Returns("s3cret");

        var result = await RunAsync("type \"{{secret:pw}}\" into the search box");

        var json = await File.ReadAllTextAsync(Path.Combine(result.Folder, RunRecordFile.Name), Ct);
        json.ShouldNotContain("s3cret");
        RunRecordFile.Load(result.Folder).Steps[0].Step.ShouldBe("type \"{{secret:pw}}\" into the search box");
    }

    // Folders are named by the second: runs close together, like a replay right after its run, must not share one.
    [Fact]
    public async Task Runs_started_in_the_same_second_get_their_own_folders()
    {
        var folders = new List<string>();
        for (var i = 0; i < 4; i++)
        {
            folders.Add((await RunAsync("click the search button")).Folder);
        }

        folders.Distinct().Count().ShouldBe(4);
        folders.ShouldAllBe(f => File.Exists(Path.Combine(f, RunRecordFile.Name)));
    }

    [Fact]
    public void A_record_reads_back_as_it_was_saved()
    {
        var record = new RunRecord(
            "Notes", "Shopping", new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero), "Failed", ReplayOf: "20261212-095900",
            Steps: [new StepRecord(1, "expect the saved message", "CheckFailed", "I can't find it.", [new FoundRecord("the saved message", null, "Not there")], "01.png")]);
        Directory.CreateDirectory(_output);

        RunRecordFile.Save(_output, record);

        // Records hold lists, which compare by reference: compare what they say instead.
        System.Text.Json.JsonSerializer.Serialize(RunRecordFile.Load(_output)).ShouldBe(System.Text.Json.JsonSerializer.Serialize(record));
    }

    // A run saved before located boxes were kept has no source or window: it loads as it was, and replays as before.
    [Fact]
    public void An_old_run_file_without_the_new_fields_still_loads()
    {
        Directory.CreateDirectory(_output);
        File.WriteAllText(Path.Combine(_output, RunRecordFile.Name), """
            {
              "app": "Shop",
              "windowTitle": "Shop - cats",
              "started": "2026-12-12T10:00:00+00:00",
              "verdict": "Passed",
              "steps": [
                {
                  "number": 1,
                  "step": "click the search button",
                  "outcome": "Done",
                  "message": "clicked button \"Search\" (element 2)",
                  "found": [
                    {
                      "description": "the search button",
                      "element": { "role": "Button", "name": "Search", "locator": "go", "occurrence": 1, "x": 320, "y": 110, "width": 60, "height": 20 },
                      "reason": "Found it"
                    }
                  ],
                  "screenshot": "01.png"
                }
              ],
              "replayOf": null,
              "proposedByVera": false
            }
            """);

        var element = RunRecordFile.Load(_output).Steps[0].Found[0].Element.ShouldNotBeNull();

        element.ShouldBe(new ElementRecord("Button", "Search", "go", 1, 320, 110, 60, 20));
        ReplaySource.Element(element).Source.ShouldBe(ElementSource.UiTree);
    }

    // A box the model drew is found again only where the window is as big: its window's place and size are kept with it.
    [Fact]
    public async Task A_located_box_is_saved_with_its_window_size()
    {
        var window = new DrawnBoxWindow(new ScreenRect(100, 100, 400, 300));
        window.Draws("the delete icon", DrawnBoxWindow.Box("Button", "Delete", new ScreenRect(300, 120, 20, 20)));

        var result = await new StepRunner(_ => window.Adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero, mode: InteractionMode.Vision)
            .RunAsync(1234, "Shop - cats", [StepParser.Parse("click the delete icon")!], null, null, null, Ct, appName: "Shop");

        result.Verdict.ShouldBe(Verdict.Passed);
        RunRecordFile.Load(result.Folder).Steps[0].Found.ShouldHaveSingleItem().Element.ShouldBe(
            new ElementRecord("Button", "Delete", "vision:Button:Delete", 1, 300, 120, 20, 20, Source: "Vision", WindowWidth: 400, WindowHeight: 300, WindowX: 100, WindowY: 100));
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private Task<StepRunResult> RunAsync(params string[] lines) =>
        new StepRunner(_ => _adapter, _llm, _secrets, _output, TimeSpan.Zero, TimeSpan.Zero)
            .RunAsync(1234, "Shop - cats", [.. lines.Select(l => StepParser.Parse(l)!)], null, null, null, Ct, appName: "Shop");

    private void ModelPoints(string description, int id, string reason) =>
        _llm.DecideNextActionAsync(Arg.Is<TestTask>(t => t.Description == $"Click {description}"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(new AgentAction(AgentActionType.Click, ActionTarget.Element(id), null, reason));
}
