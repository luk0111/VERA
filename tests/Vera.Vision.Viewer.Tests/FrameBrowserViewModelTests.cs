using Microsoft.Extensions.Time.Testing;

using SkiaSharp;

using Vera.Core;
using Vera.Vision.Frames;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Viewer.Tests;

public sealed class FrameBrowserViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-viewer-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero));
    private readonly FolderFrameSink _sink;

    public FrameBrowserViewModelTests() => _sink = new FolderFrameSink(_folder, 100, _time);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Frames_are_listed_newest_first()
    {
        var first = Write("first");
        var second = Write("second");

        new FrameBrowserViewModel(_folder).Frames.Select(f => f.Folder).ShouldBe([second, first]);
    }

    [Fact]
    public void Refresh_picks_up_a_new_frame_and_follows_the_newest()
    {
        Write("first");
        var browser = new FrameBrowserViewModel(_folder);

        var second = Write("second");
        browser.Refresh();

        browser.Frames.Count.ShouldBe(2);
        browser.Selected.ShouldNotBeNull().Folder.ShouldBe(second);
    }

    [Fact]
    public void Refresh_keeps_an_older_selection()
    {
        var first = Write("first");
        Write("second");
        var browser = new FrameBrowserViewModel(_folder);
        browser.Selected = browser.Frames.Single(f => f.Folder == first);

        Write("third");
        browser.Refresh();

        browser.Selected.ShouldNotBeNull().Folder.ShouldBe(first);
    }

    [Fact]
    public void An_answer_that_arrives_later_shows_up()
    {
        var frame = Write("first");
        var browser = new FrameBrowserViewModel(_folder);
        browser.Selected.ShouldNotBeNull().HasAnswer.ShouldBeFalse();

        _sink.SetAnswer(frame, new FrameAnswer("Click", 3, "It is the Save button"));
        browser.Refresh();

        browser.Selected.ShouldNotBeNull().AnswerText.ShouldBe("Click 3: It is the Save button");
    }

    [Fact]
    public void An_answer_keeps_the_stage_and_slider_in_place()
    {
        var frame = Write("first");
        var browser = new FrameBrowserViewModel(_folder);
        var shown = browser.Selected.ShouldNotBeNull();
        shown.SelectedStage = shown.Stages[0];
        shown.CompareSplit = 0.8;

        _sink.SetAnswer(frame, new FrameAnswer("Click", 3, "Save"));
        browser.Refresh();

        browser.Selected.ShouldBeSameAs(shown);
        shown.SelectedStage.ShouldBe(shown.Stages[0]);
        shown.CompareSplit.ShouldBe(0.8);
        shown.HasAnswer.ShouldBeTrue();
        shown.Boundaries.Single(b => b.Id == 3).IsChosen.ShouldBeTrue();
    }

    [Fact]
    public void The_chosen_boundary_is_marked()
    {
        var frame = Write("first");
        _sink.SetAnswer(frame, new FrameAnswer("Click", 3, "Save"));

        var shown = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        shown.Boundaries.Single(b => b.Id == 3).IsChosen.ShouldBeTrue();
        shown.Boundaries.Single(b => b.Id == 4).IsChosen.ShouldBeFalse();
        shown.Boundaries.Single(b => b.Id == 3).ShouldBe(new BoundaryViewModel(3, "3 Button \"Save\"", 10, 20, 80, 24, true));
    }

    [Fact]
    public void Compare_uses_the_last_stage_before_marks()
    {
        var frame = Write("first");

        var shown = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        shown.ProcessedImagePath.ShouldBe(Path.Combine(frame, "01-grayscale.png"));
        shown.Stages.Select(s => s.Name).ShouldBe(["original", "Grayscale", "marks"]);
        shown.SelectedStage.ShouldNotBeNull().Name.ShouldBe("marks");
        shown.Stages[1].Description.ShouldBe("Grayscale Amount=1");
    }

    [Fact]
    public void A_frame_sums_itself_up_for_the_header()
    {
        Write("first");

        var shown = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        shown.ChainText.ShouldBe("original → Grayscale → marks");
        shown.BoundariesText.ShouldBe("2 boundaries · from the UI tree");
        shown.IsModel.ShouldBeTrue();
    }

    [Fact]
    public void A_detection_frame_was_sent_to_the_model()
    {
        Write("first", FrameSources.Detection);

        new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull().IsModel.ShouldBeTrue();
    }

    // A lookup's frame went to the model with the OCR lines as candidates; an OCR reading never left this computer.
    [Fact]
    public void Locate_and_ocr_frames_show_their_source()
    {
        Write("located", FrameSources.Locate, BoundaryOrigins.Ocr);
        var located = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        located.Source.ShouldBe("locate");
        located.IsModel.ShouldBeTrue();
        located.BoundariesText.ShouldBe("2 boundaries · read with OCR");

        Write("read", FrameSources.Detection, BoundaryOrigins.Ocr);
        var read = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        read.IsModel.ShouldBeFalse();
        read.BoundariesText.ShouldBe("2 boundaries · read with OCR");
        read.NotSentText.ShouldBe("Read with OCR: not sent to the model");
    }

    [Fact]
    public void A_preview_says_it_was_not_sent()
    {
        Write("first", FrameSources.Preview);

        var shown = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        shown.IsModel.ShouldBeFalse();
        shown.NotSentText.ShouldBe("Preview: not sent to the model");
    }

    [Fact]
    public void A_missing_folder_gives_no_frames_and_no_error()
    {
        var browser = new FrameBrowserViewModel(Path.Combine(_folder, "nope"));

        browser.Frames.ShouldBeEmpty();
        browser.Selected.ShouldBeNull();
        browser.Status.ShouldStartWith("No frames yet");
    }

    [Fact]
    public void A_pruned_frame_disappears()
    {
        var first = Write("first");
        Write("second");
        var browser = new FrameBrowserViewModel(_folder);

        Directory.Delete(first, recursive: true);
        browser.Refresh();

        browser.Frames.ShouldHaveSingleItem();
    }

    [Fact]
    public void The_compare_slider_stays_between_0_and_1()
    {
        Write("first");
        var shown = new FrameBrowserViewModel(_folder).Selected.ShouldNotBeNull();

        shown.CompareSplit = 3;

        shown.CompareSplit.ShouldBe(1);
    }

    [Fact]
    public void Switching_modes_updates_both_toggles()
    {
        var browser = new FrameBrowserViewModel(_folder);

        browser.IsCompare = true;

        browser.Mode.ShouldBe(ViewMode.Compare);
        browser.IsStages.ShouldBeFalse();
        browser.ModeIndex.ShouldBe(1);

        browser.ModeIndex = 0;

        browser.IsStages.ShouldBeTrue();
    }

    private string Write(string title, string source = FrameSources.Model, string origin = BoundaryOrigins.UiTree)
    {
        _time.Advance(TimeSpan.FromSeconds(1));
        return _sink.Write(new FrameDraft(
            source,
            title,
            [
                new StageImage("original", new Dictionary<string, string>(), Png(), 4, 2),
                new StageImage("Grayscale", new Dictionary<string, string> { ["Amount"] = "1" }, Png(), 4, 2),
            ],
            Png(),
            PixelTransform.Identity,
            origin,
            [
                new FrameBoundary(3, "Button", "Save", new ScreenRect(10, 20, 80, 24)),
                new FrameBoundary(4, "Button", "Cancel", new ScreenRect(100, 20, 80, 24)),
            ]))!;
    }

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(4, 2);
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
