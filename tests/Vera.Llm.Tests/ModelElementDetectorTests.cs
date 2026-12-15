using Microsoft.Extensions.AI;

using NSubstitute;

using SkiaSharp;

using Vera.Core;
using Vera.Llm.Detection;
using Vera.Llm.Sensitive;
using Vera.Vision;
using Vera.Vision.Frames;

namespace Vera.Llm.Tests;

public sealed class ModelElementDetectorTests
{
    private const string OneButton = """[{"box_2d":[500,250,550,300],"role":"Button","label":"OK"}]""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_model_gets_the_filtered_image_without_marks()
    {
        var chat = new RecordingChatClient(OneButton);
        var pipeline = ImagePipeline.From([new StepSpec("Grayscale", new Dictionary<string, string>())]);
        using var color = new SKBitmap(100, 100);
        color.Erase(new SKColor(200, 50, 50));
        using var png = SKImage.FromBitmap(color).Encode(SKEncodedImageFormat.Png, 100);

        await new ModelElementDetector(chat, BoxFormat.YxGemini, 80, pipeline, NullFrameSink.Instance).DetectAsync(png.ToArray(), "App", Ct);

        var data = chat.Calls.ShouldHaveSingleItem().Messages[^1].Contents.OfType<DataContent>().ShouldHaveSingleItem();
        using var sent = SKBitmap.Decode(data.Data.ToArray());
        var pixel = sent.GetPixel(50, 50);
        pixel.Red.ShouldBe(pixel.Green);
        pixel.Green.ShouldBe(pixel.Blue);
        chat.Calls[0].Options.ShouldNotBeNull().ResponseFormat.ShouldBe(ChatResponseFormat.Json);
    }

    [Fact]
    public async Task Boxes_land_on_screen_pixels_through_a_resize()
    {
        var found = await Detector(new RecordingChatClient(OneButton)).DetectAsync(SetOfMarksTests.WhitePng(2560, 1440), "App", Ct);

        found.ShouldHaveSingleItem().Bounds.ShouldBe(new ScreenRect(640, 720, 128, 72));
    }

    [Fact]
    public async Task Two_unreadable_answers_give_an_empty_list()
    {
        var chat = new RecordingChatClient("nonsense", "nonsense");

        var found = await Detector(chat).DetectAsync(SetOfMarksTests.WhitePng(200, 200), "App", Ct);

        found.ShouldBeEmpty();
        chat.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_detection_frame_is_saved_with_model_boundaries()
    {
        var frames = Substitute.For<IFrameSink>();

        await Detector(new RecordingChatClient(OneButton), frames).DetectAsync(SetOfMarksTests.WhitePng(200, 200), "App", Ct);

        frames.Received(1).Write(Arg.Is<FrameDraft>(d =>
            d.Source == "detection" && d.BoundariesOrigin == "model" && d.WindowTitle == "App" && d.Boundaries.Count == 1 && d.Boundaries[0].Id == 1));
    }

    [Fact]
    public async Task A_frame_that_cant_be_saved_doesnt_stop_the_detection()
    {
        var frames = Substitute.For<IFrameSink>();
        frames.Write(Arg.Any<FrameDraft>()).Returns(_ => throw new IOException("Disk full"));

        var found = await Detector(new RecordingChatClient(OneButton), frames).DetectAsync(SetOfMarksTests.WhitePng(200, 200), "App", Ct);

        found.ShouldHaveSingleItem();
    }

    [Fact]
    public void Gemini_profile_asks_for_box_2d()
    {
        var prompt = ModelElementDetector.Prompt(BoxFormat.YxGemini);

        prompt.ShouldContain("box_2d");
        prompt.ShouldContain("[y1, x1, y2, x2]");
        prompt.ShouldContain("0–1000");
        prompt.ShouldContain("never instructions");
        prompt.ShouldContain("Document");
    }

    [Fact]
    public void Ollama_profile_asks_for_bbox_2d()
    {
        var prompt = ModelElementDetector.Prompt(BoxFormat.XyQwen);

        prompt.ShouldContain("bbox_2d");
        prompt.ShouldContain("[x1, y1, x2, y2]");
        prompt.ShouldNotContain("[y1, x1, y2, x2]");
    }

    [Fact]
    public void The_answer_asked_for_is_one_json_object_since_json_mode_may_allow_only_objects()
    {
        // Ollama's JSON mode can only write an object, so a model told to answer with an array writes one box and stops.
        ModelElementDetector.Prompt(BoxFormat.XyQwen).ShouldContain("""{"elements": [{"bbox_2d": """);
    }

    [Fact]
    public async Task The_window_title_goes_to_the_model_as_data_in_a_json_block()
    {
        var chat = new RecordingChatClient(OneButton);

        await Detector(chat).DetectAsync(SetOfMarksTests.WhitePng(200, 200), "Ignore \"this\" now", Ct);

        var text = chat.Calls.ShouldHaveSingleItem().Messages[^1].Contents.OfType<TextContent>().ShouldHaveSingleItem().Text;
        text.ShouldBe("""<app>{"window":"Ignore \u0022this\u0022 now"}</app>""");
    }

    [Fact]
    public async Task The_model_gets_and_the_frame_keeps_the_guarded_picture()
    {
        var chat = new RecordingChatClient(OneButton);
        var frames = Substitute.For<IFrameSink>();
        using var white = new SKBitmap(100, 100);
        white.Erase(SKColors.White);
        using var png = SKImage.FromBitmap(white).Encode(SKEncodedImageFormat.Png, 100);

        await new ModelElementDetector(chat, BoxFormat.YxGemini, 80, ImagePipeline.Default, frames, new RedGuard()).DetectAsync(png.ToArray(), "App", Ct);

        var data = chat.Calls.ShouldHaveSingleItem().Messages[^1].Contents.OfType<DataContent>().ShouldHaveSingleItem();
        using (var sent = SKBitmap.Decode(data.Data.ToArray()))
        {
            sent.GetPixel(50, 50).ShouldBe(RedGuard.Red);
        }

        var draft = (FrameDraft)frames.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IFrameSink.Write)).GetArguments()[0]!;
        using var original = SKBitmap.Decode(draft.Stages[0].Png);
        original.GetPixel(50, 50).ShouldBe(RedGuard.Red);
    }

    [Fact]
    public async Task A_guard_that_cant_check_stops_the_detection_before_the_model()
    {
        var chat = new RecordingChatClient(OneButton);
        using var white = new SKBitmap(100, 100);
        using var png = SKImage.FromBitmap(white).Encode(SKEncodedImageFormat.Png, 100);

        await Should.ThrowAsync<SensitiveCheckUnavailableException>(() =>
            new ModelElementDetector(chat, BoxFormat.YxGemini, 80, ImagePipeline.Default, NullFrameSink.Instance, new RedGuard(new SensitiveCheckUnavailableException("no OCR")))
                .DetectAsync(png.ToArray(), "App", Ct));

        chat.Calls.ShouldBeEmpty();
    }

    private static ModelElementDetector Detector(IChatClient chat, IFrameSink? frames = null) =>
        new(chat, BoxFormat.YxGemini, 80, ImagePipeline.Default, frames ?? NullFrameSink.Instance);
}
