using SkiaSharp;

using Vera.Core;
using Vera.Input;
using Vera.Vision;
using Vera.Vision.Detection;
using Vera.Vision.Frames;

namespace Vera.Application.Tests;

public sealed class VisionPreviewServiceTests
{
    private const int App = 42;

    private static readonly UiElement Window = new(0, "Window", "Shop", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement Password = new(1, "Edit", "Password", new ScreenRect(110, 110, 200, 20), true, "pw", "s3cret");
    private static readonly UiElement Save = new(2, "Button", "Save", new ScreenRect(110, 150, 80, 20), true, "save");

    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly IFrameSink _frames = Substitute.For<IFrameSink>();

    public VisionPreviewServiceTests()
    {
        _frames.Write(Arg.Any<FrameDraft>()).Returns("frame-1");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_preview_writes_a_preview_frame()
    {
        ScreenShows(Window, Password, Save);

        var result = await Service().PreviewAsync(App, "Shop", 0, Ct);

        result.ShouldBe(new PreviewResult("frame-1", null));
        _frames.Received(1).Write(Arg.Is<FrameDraft>(d => d.Source == "preview" && d.WindowTitle == "Shop" && d.Boundaries.Count == 2));
        _frames.DidNotReceiveWithAnyArgs().SetAnswer(default!, default!);
    }

    [Fact]
    public async Task The_preview_marks_only_the_models_share()
    {
        ScreenShows(Window, Password, Save);

        await Service(maxElements: 1).PreviewAsync(App, "Shop", 0, Ct);

        _frames.Received(1).Write(Arg.Is<FrameDraft>(d => d.Boundaries.Count == 1 && d.Boundaries[0].Name == "Password"));
    }

    [Fact]
    public async Task A_window_that_cant_be_read_gives_a_problem_and_no_frame()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is gone."));

        var result = await Service().PreviewAsync(App, "Shop", 0, Ct);

        result.ShouldBe(new PreviewResult(null, "The app is gone."));
        _frames.DidNotReceiveWithAnyArgs().Write(default!);
    }

    [Fact]
    public async Task A_screen_that_cant_be_seen_gives_a_problem_and_no_frame()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>())
            .Returns<ScreenState>(_ => throw new ScreenUnavailableException(ScreenUnavailableReason.BlackFrame, "No screen recording permission."));

        var result = await Service().PreviewAsync(App, "Shop", 0, Ct);

        result.ShouldBe(new PreviewResult(null, "No screen recording permission."));
        _frames.DidNotReceiveWithAnyArgs().Write(default!);
    }

    [Fact]
    public async Task A_screenshot_that_isnt_an_image_gives_a_problem_and_no_frame()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop", [Window, Password, Save], new byte[] { 1, 2, 3 }, []));

        var result = await Service().PreviewAsync(App, "Shop", 0, Ct);

        result.FrameFolder.ShouldBeNull();
        result.Problem.ShouldStartWith("The screenshot couldn't be read");
        _frames.DidNotReceiveWithAnyArgs().Write(default!);
    }

    [Fact]
    public async Task A_window_without_elements_gives_a_problem()
    {
        ScreenShows(Window);

        (await Service().PreviewAsync(App, "Shop", 0, Ct)).Problem.ShouldBe(VisionPreviewService.NoElements);
    }

    [Fact]
    public async Task In_vision_mode_no_elements_says_the_model_found_none()
    {
        ScreenShows(Window);

        var result = await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, _frames, 80, mode: InteractionMode.Vision).PreviewAsync(App, "Shop", 0, Ct);

        result.Problem.ShouldBe(VisionPreviewService.NoElementsSeen);
    }

    [Fact]
    public async Task Saving_off_says_so()
    {
        ScreenShows(Window, Password, Save);

        var result = await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, NullFrameSink.Instance, 80).PreviewAsync(App, "Shop", 0, Ct);

        result.ShouldBe(new PreviewResult(null, VisionPreviewService.SavingOff));
    }

    [Fact]
    public async Task Secrets_typed_earlier_stay_hidden_in_the_preview()
    {
        var trail = new SecretTrail();
        trail.Typed(App, Password, ["s3cret"]);
        ScreenShows(Window, Password, Save);

        await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, _frames, 80, trail: trail).PreviewAsync(App, "Shop", 0, Ct);

        var draft = (FrameDraft)_frames.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IFrameSink.Write)).GetArguments()[0]!;
        using var original = SKBitmap.Decode(draft.Stages[0].Png);
        original.GetPixel(20, 20).ShouldBe(SKColors.Black);
    }

    // For a model that doesn't run on this computer, the preview is covered as the model call would be (#31).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_preview_is_covered_only_for_a_model_elsewhere(bool hosted)
    {
        ScreenShows(Window, Password, Save);

        await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, _frames, 80, hideWords: hosted ? [] : null, textReader: NothingToRead()).PreviewAsync(App, "Shop", 0, Ct);

        var draft = (FrameDraft)_frames.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IFrameSink.Write)).GetArguments()[0]!;
        using var original = SKBitmap.Decode(draft.Stages[0].Png);
        // Near the field's top edge: the box's label is written in the middle.
        original.GetPixel(20, 11).ShouldBe(hosted ? SKColors.Black : SKColors.White);
    }

    // A picture the model wouldn't get has no preview either; the tester reads why (#31).
    [Fact]
    public async Task A_picture_that_cant_be_read_has_no_preview_and_says_why()
    {
        ScreenShows(Window, Save);

        var result = await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, _frames, 80, hideWords: []).PreviewAsync(App, "Shop", 0, Ct);

        result.Problem.ShouldNotBeNull().ShouldContain("was not sent");
        _frames.DidNotReceiveWithAnyArgs().Write(default!);
    }

    private static ITextReader NothingToRead()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ScreenText>());
        return reader;
    }

    [Fact]
    public async Task The_preview_covers_text_with_personal_data_like_a_model_call()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns([new ScreenText("jane.doe@example.com", new ScreenRect(10, 100, 200, 20), 1)]);
        ScreenShows(Window, Save);

        await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, _frames, 80, hideWords: [], textReader: reader).PreviewAsync(App, "Shop", 0, Ct);

        var draft = (FrameDraft)_frames.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IFrameSink.Write)).GetArguments()[0]!;
        using var original = SKBitmap.Decode(draft.Stages[0].Png);
        original.GetPixel(100, 101).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task The_preview_covers_a_face_like_a_model_call()
    {
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new FoundPicture(PictureKind.Face, new ScreenRect(10, 100, 60, 60))]);
        ScreenShows(Window, Save);

        await new VisionPreviewService(_ => _adapter, ImagePipeline.Default, _frames, 80, hideWords: [], textReader: NothingToRead(), pictures: finder).PreviewAsync(App, "Shop", 0, Ct);

        var draft = (FrameDraft)_frames.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IFrameSink.Write)).GetArguments()[0]!;
        using var original = SKBitmap.Decode(draft.Stages[0].Png);
        original.GetPixel(40, 102).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task A_preview_in_vision_mode_reads_with_a_vision_target()
    {
        ScreenShows(Window, Save);
        AppTarget? seen = null;

        await new VisionPreviewService(t => { seen = t; return _adapter; }, ImagePipeline.Default, _frames, 80, mode: InteractionMode.Vision).PreviewAsync(App, "Shop", 0, Ct);

        seen.ShouldNotBeNull().Mode.ShouldBe(InteractionMode.Vision);
    }

    // Read with OCR, the model never gets the list: /preview saves the picture with the lines OCR found, without marks and without the model.
    [Fact]
    public async Task Preview_in_ocr_reading_saves_the_ocr_boxes()
    {
        var total = new UiElement(1, VisionRoles.ReadText, "Total", new ScreenRect(110, 150, 80, 20), true, "vision:ReadText:Total", Source: ElementSource.Vision);
        var pay = new UiElement(2, VisionRoles.ReadText, "Pay", new ScreenRect(300, 350, 40, 20), true, "vision:ReadText:Pay", Source: ElementSource.Vision);
        var locating = OcrReading(Window, total, pay);

        var result = await new VisionPreviewService(_ => locating, ImagePipeline.Default, _frames, maxElements: 1, mode: InteractionMode.Vision).PreviewAsync(App, "Shop", 0, Ct);

        result.ShouldBe(new PreviewResult("frame-1", null));
        var draft = (FrameDraft)_frames.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IFrameSink.Write)).GetArguments()[0]!;
        draft.Source.ShouldBe(FrameSources.Preview);
        draft.BoundariesOrigin.ShouldBe(BoundaryOrigins.Ocr);
        draft.Boundaries.ShouldBe(
        [
            new FrameBoundary(1, VisionRoles.ReadText, "Total", new ScreenRect(10, 50, 80, 20)),
            new FrameBoundary(2, VisionRoles.ReadText, "Pay", new ScreenRect(200, 250, 40, 20)),
        ]);
        draft.Stages.Select(s => s.Name).ShouldBe(["original"]);
        draft.SentPng.ShouldBe(draft.Stages[0].Png);
    }

    // A window with no text at all is a valid OCR reading: the locator still finds things on it.
    [Fact]
    public async Task Preview_in_ocr_reading_of_a_window_without_text_still_saves_the_picture()
    {
        var locating = OcrReading(Window);

        var result = await new VisionPreviewService(_ => locating, ImagePipeline.Default, _frames, 80, mode: InteractionMode.Vision).PreviewAsync(App, "Shop", 0, Ct);

        result.ShouldBe(new PreviewResult("frame-1", null));
        _frames.Received(1).Write(Arg.Is<FrameDraft>(d => d.BoundariesOrigin == BoundaryOrigins.Ocr && d.Boundaries.Count == 0));
    }

    private static ILocatingAdapter OcrReading(params UiElement[] elements)
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop", elements, data.ToArray(), []));
        return locating;
    }

    private VisionPreviewService Service(int maxElements = 80) => new(_ => _adapter, ImagePipeline.Default, _frames, maxElements);

    private void ScreenShows(params UiElement[] elements)
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop", elements, data.ToArray(), []));
    }
}
