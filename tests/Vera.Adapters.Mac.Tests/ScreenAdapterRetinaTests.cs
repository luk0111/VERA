using Microsoft.Extensions.Time.Testing;

using SkiaSharp;

using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Input;
using Vera.Vision.Detection;

namespace Vera.Adapters.Mac.Tests;

/// <summary>Pure Computer Vision on a Mac: window bounds come in points, the screenshot has two pixels per point (Retina).</summary>
public sealed class ScreenAdapterRetinaTests
{
    private static readonly ScreenRect WindowPoints = new(100, 200, 400, 300);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new();
    private readonly FakeGeometry _geometry = new();
    private readonly RetinaScreen _screen = new();

    [Fact]
    public async Task Elements_are_in_the_screenshots_pixels()
    {
        await using var adapter = await StartedAsync();

        var state = await ReadAsync(adapter);

        state.Elements[0].Bounds.ShouldBe(new ScreenRect(200, 400, 800, 600));
        state.Elements[1].ShouldSatisfyAllConditions(e => e.Name.ShouldBe("Save"), e => e.Bounds.ShouldBe(new ScreenRect(220, 420, 100, 40)));
    }

    [Fact]
    public async Task A_click_lands_on_the_elements_centre_in_the_screenshot()
    {
        await using var adapter = await StartedAsync();
        await ReadAsync(adapter);

        await adapter.ClickAsync(ActionTarget.Element(1), ClickKind.Left, Ct);

        // MacScreen turns screenshot pixels into points itself: (70, 40) is 35, 20 points into the window.
        _screen.Clicks.ShouldBe([(70, 40)]);
    }

    // As for a browser's address bar: nothing is clicked.
    [Theory]
    [InlineData("wikipedia.org", "ctrl+l, ctrl+a, \"wikipedia.org\"")]
    [InlineData("", "ctrl+l, ctrl+a, delete")]
    public async Task Keys_that_go_to_a_field_come_before_the_text(string text, string keyboard)
    {
        await using var adapter = await StartedAsync();
        await ReadAsync(adapter);

        await adapter.TypeAfterKeysAsync("ctrl+l", text, Ct);

        string.Join(", ", _screen.Keyboard).ShouldBe(keyboard);
        _screen.Clicks.ShouldBeEmpty();
    }

    [Fact]
    public async Task Nothing_is_typed_in_a_window_that_moved()
    {
        await using var adapter = await StartedAsync();
        await ReadAsync(adapter);
        _geometry.Bounds = WindowPoints with { X = 101 };

        (await Should.ThrowAsync<InvalidOperationException>(() => adapter.TypeAfterKeysAsync("ctrl+l", "wikipedia.org", Ct))).Message.ShouldBe(ScreenAdapter.WindowMoved);
        _screen.Keyboard.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_window_that_moved_is_noticed_in_points()
    {
        await using var adapter = await StartedAsync();
        await ReadAsync(adapter);

        _geometry.Bounds = WindowPoints with { X = 101 };

        var error = await Should.ThrowAsync<InvalidOperationException>(() => adapter.ClickAsync(ActionTarget.Element(1), ClickKind.Left, Ct));
        error.Message.ShouldBe(ScreenAdapter.WindowMoved);
        _screen.Clicks.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_window_is_let_go_when_the_adapter_is_done()
    {
        var adapter = await StartedAsync();
        await ReadAsync(adapter);

        await adapter.DisposeAsync();

        _geometry.Released.ShouldBe(1);
    }

    // Replay and memory keep a drawn box with its reading's element 0 (the window, in the screenshot's pixels) and give that size back to Remember:
    // on a Retina Mac that is pixels, not the window's points.
    [Fact]
    public async Task A_box_is_remembered_with_its_readings_window_size_in_pixels()
    {
        await using var adapter = await StartedAsync();
        var window = (await ReadAsync(adapter)).Elements[0].Bounds;
        var known = new UiElement(9, "Button", "Close", new ScreenRect(window.X + 40, window.Y + 20, 20, 20), true, "vision:Button:Close", Source: ElementSource.Vision);

        adapter.Remember(known, WindowPoints.Width, WindowPoints.Height).ShouldBeFalse();
        adapter.Remember(known, window.Width, window.Height).ShouldBeTrue();
        await adapter.ClickAsync(ActionTarget.Element(adapter.Latest.ShouldNotBeNull().Elements[^1].Id), ClickKind.Left, Ct);

        // 50, 30 pixels into the window's picture.
        _screen.Clicks.ShouldBe([(50, 30)]);
    }

    [Theory]
    [InlineData(400, 300, 100, 200)]
    [InlineData(800, 600, 200, 400)]
    public void The_window_is_scaled_like_its_screenshot(int frameWidth, int frameHeight, int x, int y) =>
        ScreenAdapter.InImagePixels(WindowPoints, new ScreenFrame(frameWidth, frameHeight, 1, frameWidth, frameHeight, [], DateTimeOffset.UnixEpoch, 1))
            .ShouldBe(new ScreenRect(x, y, frameWidth, frameHeight));

    [Fact]
    public void Finding_a_window_needs_a_running_app()
    {
        var geometry = new MacWindowGeometry();

        Should.Throw<NotSupportedException>(() => geometry.Find(new AppTarget("Demo", AppPlatform.Screen, "")));
        Should.Throw<InvalidOperationException>(() => geometry.Find(new AppTarget("Demo", AppPlatform.Screen, "", ProcessId: int.MaxValue)))
            .Message.ShouldBe(MacWindowGeometry.WindowGone);
    }

    private async Task<ScreenAdapter> StartedAsync()
    {
        var adapter = new ScreenAdapter(_screen, new FakeDetector(new DetectedElement("Button", "Save", new ScreenRect(20, 20, 100, 40))), null, new VisionReadingCache(), 2.0, _geometry, _time);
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

    private sealed class FakeDetector(params DetectedElement[] elements) : IElementDetector
    {
        public Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DetectedElement>>(elements);
    }

    private sealed class FakeGeometry : IWindowGeometry
    {
        public ScreenRect? Bounds { get; set; } = WindowPoints;

        public int Released { get; private set; }

        public nint Find(AppTarget target) => 7;

        public ScreenRect? VisibleBounds(nint window) => Bounds;

        public bool IsMinimized(nint window) => false;

        public Task<bool> BringToFrontAsync(nint window, CancellationToken ct) => Task.FromResult(false);

        public string Title(nint window) => "Demo";

        public void Release(nint window) => Released++;
    }

    /// <summary>A Retina screen: an area of points comes back with twice as many pixels. Records clicks in those pixels.</summary>
    private sealed class RetinaScreen : IScreen
    {
        private long _sequence;

        public List<(int X, int Y)> Clicks { get; } = [];

        /// <summary>The keys as they were pressed, and typed text in quotes.</summary>
        public List<string> Keyboard { get; } = [];

        public Task<ScreenFrame> ScreenshotAsync(double? scale = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<ScreenFrame> ScreenshotAreaAsync(int left, int top, int width, int height, CancellationToken ct = default)
        {
            using var bitmap = new SKBitmap(width * 2, height * 2);
            bitmap.Erase(SKColors.White);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new ScreenFrame(width * 2, height * 2, 2, width * 2, height * 2, data.ToArray(), DateTimeOffset.UnixEpoch, ++_sequence));
        }

        public Task ClickAsync(int x, int y, MouseButton button = MouseButton.Left, int clicks = 1, CancellationToken ct = default)
        {
            Clicks.Add((x, y));
            return Task.CompletedTask;
        }

        public Task MoveAsync(int x, int y, CancellationToken ct = default) => Task.CompletedTask;

        public Task ScrollAsync(int x, int y, int deltaY, int deltaX = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task DragAsync(int fromX, int fromY, int toX, int toY, MouseButton button = MouseButton.Left, CancellationToken ct = default) => Task.CompletedTask;

        public Task TypeTextAsync(string text, TypeTextOptions? options = null, CancellationToken ct = default)
        {
            Keyboard.Add($"\"{text}\"");
            return Task.CompletedTask;
        }

        public Task KeyAsync(string combo, int repeat = 1, CancellationToken ct = default)
        {
            Keyboard.Add(combo);
            return Task.CompletedTask;
        }
    }
}
