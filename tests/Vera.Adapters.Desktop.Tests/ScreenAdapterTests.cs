using Microsoft.Extensions.Time.Testing;

using SkiaSharp;

using Vera.Core;
using Vera.Input;
using Vera.Input.Testing;
using Vera.Vision.Detection;

namespace Vera.Adapters.Desktop.Tests;

public sealed class ScreenAdapterTests
{
    private const nint Handle = 42;

    private static readonly ScreenRect Window = new(100, 200, 400, 300);
    private static readonly byte[] White = Png(SKColors.White);
    private static readonly byte[] Black = Png(SKColors.Black);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new();
    private readonly FakeGeometry _geometry = new();
    private readonly FakeDetector _detector = new(new DetectedElement("Button", "Search", new ScreenRect(10, 50, 80, 20)), new DetectedElement("Button", "OK", new ScreenRect(10, 10, 50, 20)));

    [Fact]
    public async Task Elements_come_from_the_detector_numbered_top_to_bottom()
    {
        await using var adapter = await StartedAsync(new FakeScreen([White]), new VisionReadingCache());

        var state = await ReadAsync(adapter);

        state.WindowTitle.ShouldBe("Demo");
        state.Elements[0].Id.ShouldBe(0);
        state.Elements[0].Role.ShouldBe("Window");
        state.Elements[0].Bounds.ShouldBe(Window);
        state.Elements[1].ShouldSatisfyAllConditions(e => e.Id.ShouldBe(1), e => e.Name.ShouldBe("OK"), e => e.Locator.ShouldBe("vision:Button:OK"));
        state.Elements[2].ShouldSatisfyAllConditions(e => e.Id.ShouldBe(2), e => e.Name.ShouldBe("Search"));
        state.Elements.ShouldAllBe(e => e.Source == ElementSource.Vision);
    }

    [Fact]
    public async Task Element_bounds_are_on_the_screen()
    {
        await using var adapter = await StartedAsync(new FakeScreen([White]), new VisionReadingCache());

        var state = await ReadAsync(adapter);

        state.Elements[1].Bounds.ShouldBe(new ScreenRect(110, 210, 50, 20));
    }

    [Fact]
    public async Task Clicking_an_element_clicks_the_centre_of_its_box()
    {
        var screen = new FakeScreen([White]);
        await using var adapter = await StartedAsync(screen, new VisionReadingCache());
        await ReadAsync(adapter);

        await adapter.ClickAsync(ActionTarget.Element(1), ClickKind.Left, Ct);

        // (135, 220) on the screen; the input layer takes points in the window screenshot's pixels, which start at (100, 200).
        screen.Actions[^1].ShouldBe(new Clicked(35, 20, MouseButton.Left, 1));
    }

    [Fact]
    public async Task Clicking_a_point_clicks_it()
    {
        var screen = new FakeScreen([White]);
        await using var adapter = await StartedAsync(screen, new VisionReadingCache());
        await ReadAsync(adapter);

        await adapter.ClickAsync(ActionTarget.At(new ScreenPoint(300, 250)), ClickKind.Left, Ct);

        screen.Actions[^1].ShouldBe(new Clicked(200, 50, MouseButton.Left, 1));
    }

    [Fact]
    public async Task Two_adapters_on_an_unchanged_window_detect_once()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen([White]), cache);
        await using var second = await StartedAsync(new FakeScreen([White]), cache);

        await ReadAsync(first);
        var state = await ReadAsync(second);

        _detector.Calls.ShouldBe(1);
        state.Elements.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_forgotten_reading_is_detected_again()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen([White]), cache);
        await using var second = await StartedAsync(new FakeScreen([White]), cache);

        await ReadAsync(first);
        cache.Forget();
        await ReadAsync(second);

        _detector.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_changed_picture_is_detected_again()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen([White]), cache);
        await using var second = await StartedAsync(new FakeScreen([Black]), cache);

        await ReadAsync(first);
        await ReadAsync(second);

        _detector.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_reading_where_the_detector_found_nothing_is_not_reused()
    {
        var cache = new VisionReadingCache();
        var empty = new FakeDetector();
        await using var first = await StartedAsync(new FakeScreen([White]), cache, empty);
        await using var second = await StartedAsync(new FakeScreen([White]), cache, empty);

        await ReadAsync(first);
        await ReadAsync(second);

        empty.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task It_waits_for_the_picture_to_settle_before_detecting()
    {
        await using var adapter = await StartedAsync(new FakeScreen([White, Black, Black]), new VisionReadingCache());

        var state = await ReadAsync(adapter);

        _detector.Seen.ShouldBe([Black]);
        state.ScreenshotPng.ToArray().ShouldBe(Black);
    }

    [Fact]
    public async Task Acting_after_the_window_moved_fails()
    {
        var screen = new FakeScreen([White]);
        await using var adapter = await StartedAsync(screen, new VisionReadingCache());
        await ReadAsync(adapter);
        _geometry.Bounds = Window with { X = 150 };

        var e = await Should.ThrowAsync<InvalidOperationException>(() => adapter.ClickAsync(ActionTarget.Element(1), ClickKind.Left, Ct));

        e.Message.ShouldContain("moved");
        screen.Actions.ShouldNotContain(a => a is Clicked);
    }

    [Fact]
    public async Task A_minimized_window_is_refused()
    {
        await using var adapter = await StartedAsync(new FakeScreen([White]), new VisionReadingCache());
        _geometry.Minimized = true;

        var e = await Should.ThrowAsync<InvalidOperationException>(() => adapter.GetScreenStateAsync(Ct));

        e.Message.ShouldContain("minimized");
        _detector.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task A_minimized_window_the_system_restores_is_read()
    {
        await using var adapter = await StartedAsync(new FakeScreen([White]), new VisionReadingCache());
        _geometry.Minimized = true;
        _geometry.Restores = true;

        await ReadAsync(adapter);

        _detector.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task A_model_that_never_answers_stops_the_reading_after_the_time_limit()
    {
        await using var adapter = await StartedAsync(new FakeScreen([White]), new VisionReadingCache(), new SilentDetector());

        // ReadAsync moves the fake clock on until the reading ends.
        var error = await Should.ThrowAsync<InvalidOperationException>(() => ReadAsync(adapter));

        error.Message.ShouldContain("took longer than");
    }

    [Fact]
    public async Task A_box_the_locator_draws_can_be_clicked()
    {
        var screen = new FakeScreen([White]);
        var locator = new FakeLocator(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), "The X"));
        await using var adapter = await StartedAsync(screen, new VisionReadingCache(), locator: locator);
        await ReadAsync(adapter);

        var result = await adapter.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);
        await adapter.ClickAsync(ActionTarget.Element(3), ClickKind.Left, Ct);

        result.Element.ShouldNotBeNull().ShouldSatisfyAllConditions(
            e => e.Id.ShouldBe(3), e => e.Bounds.ShouldBe(new ScreenRect(400, 210, 20, 20)), e => e.Locator.ShouldBe("vision:Button:Close"));
        screen.Actions[^1].ShouldBe(new Clicked(310, 20, MouseButton.Left, 1));
    }

    [Fact]
    public async Task With_a_locator_a_window_with_no_text_is_read_once()
    {
        var cache = new VisionReadingCache();
        var empty = new FakeDetector();
        var locator = new FakeLocator(new NotThere("Nothing"));
        await using var first = await StartedAsync(new FakeScreen([White]), cache, empty, locator);
        await using var second = await StartedAsync(new FakeScreen([White]), cache, empty, locator);

        await ReadAsync(first);
        var state = await ReadAsync(second);
        var result = await second.LocateAsync("Save", LocateCare.Act, wantsField: false, Ct);

        empty.Calls.ShouldBe(1);
        state.Elements.ShouldHaveSingleItem();
        result.ShouldBe(new LocateResult(null, "Nothing", false));
        locator.Questions.ShouldHaveSingleItem().Candidates.ShouldBeEmpty();
    }

    private sealed class FakeLocator(params LocateAnswer[] answers) : IElementLocator
    {
        private readonly Queue<LocateAnswer> _answers = new(answers);

        public List<LocateQuestion> Questions { get; } = [];

        public Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct)
        {
            Questions.Add(question);
            return Task.FromResult(_answers.Dequeue());
        }
    }

    private sealed class SilentDetector : IElementDetector
    {
        public async Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        }
    }

    private async Task<ScreenAdapter> StartedAsync(IScreen screen, VisionReadingCache cache, IElementDetector? detector = null, IElementLocator? locator = null)
    {
        var adapter = new ScreenAdapter(screen, detector ?? _detector, locator, cache, 2.0, _geometry, _time);
        await adapter.StartAsync(new AppTarget("Demo", AppPlatform.Screen, "", ProcessId: 1), Ct);
        return adapter;
    }

    // The settle waits run on the fake clock, so the clock is moved on until the reading is done.
    private async Task<ScreenState> ReadAsync(ScreenAdapter adapter)
    {
        var reading = adapter.GetScreenStateAsync(Ct);
        while (!reading.IsCompleted)
        {
            _time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(1, Ct);
        }

        return await reading;
    }

    private static byte[] Png(SKColor color)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Window.Width, Window.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class FakeDetector(params DetectedElement[] elements) : IElementDetector
    {
        public int Calls { get; private set; }

        public List<byte[]> Seen { get; } = [];

        public Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct)
        {
            Calls++;
            Seen.Add(screenshotPng.ToArray());
            return Task.FromResult<IReadOnlyList<DetectedElement>>(elements);
        }
    }

    private sealed class FakeGeometry : IWindowGeometry
    {
        public ScreenRect? Bounds { get; set; } = Window;

        public bool Minimized { get; set; }

        /// <summary>Whether bringing the window to the front restores it, as on Windows.</summary>
        public bool Restores { get; set; }

        public nint Find(AppTarget target) => Handle;

        public ScreenRect? VisibleBounds(nint window) => Bounds;

        public bool IsMinimized(nint window) => Minimized;

        public Task<bool> BringToFrontAsync(nint window, CancellationToken ct)
        {
            Minimized &= !Restores;
            return Task.FromResult(false);
        }

        public string Title(nint window) => "Demo";

        public void Release(nint window)
        {
        }
    }
}
