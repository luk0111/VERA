using SkiaSharp;

using Vera.Core;
using Vera.Vision.Detection;
using Vera.Vision.Frames;

namespace Vera.Application.Tests;

public sealed class OcrElementDetectorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_line_becomes_a_read_text_element()
    {
        var file = new ScreenRect(10, 5, 40, 12);
        var save = new ScreenRect(10, 30, 40, 12);
        var detector = new OcrElementDetector(new FakeReader([Line("File", file), Line(" Save ", save), Line("  ", new ScreenRect(0, 0, 5, 5))]), NullFrameSink.Instance);

        var found = await detector.DetectAsync(Png(), "Editor", Ct);

        found.ShouldBe([new DetectedElement(VisionRoles.ReadText, "File", file), new DetectedElement(VisionRoles.ReadText, "Save", save)]);
    }

    [Fact]
    public async Task A_window_with_a_password_lists_no_lines()
    {
        var detector = new OcrElementDetector(new FakeReader([Line("Welcome back", new ScreenRect(10, 5, 80, 12))]), NullFrameSink.Instance);

        var found = await detector.DetectAsync(Png(), "Sign in", Ct);

        found.ShouldBeEmpty();
    }

    [Fact]
    public async Task Text_next_to_a_login_label_is_hidden()
    {
        var label = Line("Email:", new ScreenRect(10, 10, 50, 12));
        var value = Line("ana@example.com", new ScreenRect(70, 10, 100, 12));
        var detector = new OcrElementDetector(new FakeReader([label, value]), NullFrameSink.Instance);

        var found = await detector.DetectAsync(Png(), "Profile", Ct);

        found.Select(e => e.Name).ShouldBe(["Email:", "[hidden]"]);
    }

    [Fact]
    public async Task No_text_is_an_empty_reading_not_an_error()
    {
        var fallbackCalls = 0;
        var model = new FakeDetector(() => fallbackCalls++);
        var detector = new OcrUnavailableFallbackDetector(new OcrElementDetector(new FakeReader([]), NullFrameSink.Instance), model, _ => { });

        var found = await detector.DetectAsync(Png(), "Icons", Ct);

        found.ShouldBeEmpty();
        fallbackCalls.ShouldBe(0);
    }

    [Fact]
    public async Task When_ocr_cant_run_the_model_lists_the_elements_and_vera_says_why_once()
    {
        var modelCalls = 0;
        var told = new List<string>();
        var detector = new OcrUnavailableFallbackDetector(
            new OcrElementDetector(new FakeReader(new InvalidOperationException("no OCR language")), NullFrameSink.Instance),
            new FakeDetector(() => modelCalls++),
            told.Add);

        await detector.DetectAsync(Png(), "App", Ct);
        await detector.DetectAsync(Png(), "App", Ct);

        modelCalls.ShouldBe(2);
        told.ShouldBe(["no OCR language"]);
    }

    // The screen adapter keeps a reading of a window with no text only when OCR read it: a model that listed nothing failed.
    [Fact]
    public async Task What_the_model_listed_instead_of_ocr_says_so()
    {
        var fallback = new OcrUnavailableFallbackDetector(
            new OcrElementDetector(new FakeReader(new InvalidOperationException("no OCR language")), NullFrameSink.Instance), new FakeDetector(() => { }), _ => { });
        var read = new OcrUnavailableFallbackDetector(new OcrElementDetector(new FakeReader([]), NullFrameSink.Instance), new FakeDetector(() => { }), _ => { });

        (await fallback.DetectAsync(Png(), "App", Ct)).ShouldBeOfType<ModelListedElements>().ShouldBeEmpty();
        (await read.DetectAsync(Png(), "App", Ct)).ShouldNotBeOfType<ModelListedElements>();
    }

    [Fact]
    public async Task The_frame_has_the_original_picture_and_numbered_ocr_boundaries()
    {
        var sink = new RecordingSink();
        var box = new ScreenRect(10, 5, 40, 12);
        await new OcrElementDetector(new FakeReader([Line("File", box)]), sink).DetectAsync(Png(), "Editor", Ct);

        var draft = sink.Drafts.ShouldHaveSingleItem();
        draft.Source.ShouldBe(FrameSources.Detection);
        draft.BoundariesOrigin.ShouldBe(BoundaryOrigins.Ocr);
        draft.Stages.Count.ShouldBe(1);
        draft.Boundaries.ShouldBe([new FrameBoundary(1, VisionRoles.ReadText, "File", box)]);
    }

    private static ScreenText Line(string text, ScreenRect box) => new(text, box, 1.0);

    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(200, 100, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class FakeReader : ITextReader
    {
        private readonly IReadOnlyList<ScreenText> _lines;
        private readonly Exception? _error;

        public FakeReader(IReadOnlyList<ScreenText> lines) => _lines = lines;

        public FakeReader(Exception error)
        {
            _lines = [];
            _error = error;
        }

        public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct) =>
            _error is null ? Task.FromResult(_lines) : throw _error;
    }

    private sealed class FakeDetector(Action called) : IElementDetector
    {
        public Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
        {
            called();
            return Task.FromResult<IReadOnlyList<DetectedElement>>([]);
        }
    }

    private sealed class RecordingSink : IFrameSink
    {
        public List<FrameDraft> Drafts { get; } = [];

        public string? Write(FrameDraft draft)
        {
            Drafts.Add(draft);
            return null;
        }

        public void SetAnswer(string frameFolder, FrameAnswer answer)
        {
        }
    }
}
