using Vera.Core;
using Vera.Input;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Adapters.Desktop;

/// <summary>
/// Sees a running Windows app's window only as a picture: a detector (a vision model) finds its elements in the screenshot,
/// numbered like <see cref="DesktopAdapter"/> numbers UI Automation's. Acts with the mouse and keyboard at the elements' box centres.
/// Uses no UI Automation, so it works on apps that have none, e.g. inside a remote desktop window.
/// </summary>
public sealed class ScreenAdapter : IAppAdapter
{
    /// <summary>How long the picture must stay the same before it counts as settled, e.g. after an animation.</summary>
    private static readonly TimeSpan SettleStep = TimeSpan.FromMilliseconds(300);

    /// <summary>A picture that never settles (a video, a spinner) is read as it is after this long.</summary>
    private static readonly TimeSpan SettleCap = TimeSpan.FromSeconds(3);

    /// <summary>The longest one model call may take to find a window's elements.</summary>
    internal static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(90);

    /// <summary>How long Windows gets to redraw a window it just brought to the front.</summary>
    private static readonly TimeSpan RedrawTime = TimeSpan.FromMilliseconds(200);

    private readonly IScreen _screen;
    private readonly IElementDetector _detector;
    private readonly VisionReadingCache _cache;
    private readonly double _reuseThreshold;
    private readonly IWindowGeometry _geometry;
    private readonly TimeProvider _time;
    private nint _window;

    // The latest reading. Its window bounds are also the latest screenshot's area, which clicks are mapped with.
    private ScreenState? _state;
    private ScreenRect? _windowBounds;

    /// <param name="reuseThreshold">How different a window's picture may be from the cached one and still reuse its elements, as in <see cref="ScreenSimilarity.AlmostSame"/>.</param>
    public ScreenAdapter(IScreen screen, IElementDetector detector, VisionReadingCache cache, double reuseThreshold)
        : this(screen, detector, cache, reuseThreshold, new Win32WindowGeometry(), TimeProvider.System)
    {
    }

    internal ScreenAdapter(IScreen screen, IElementDetector detector, VisionReadingCache cache, double reuseThreshold, IWindowGeometry geometry, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(time);
        _screen = screen;
        _detector = detector;
        _cache = cache;
        _reuseThreshold = reuseThreshold;
        _geometry = geometry;
        _time = time;
    }

    /// <summary>Attaches to the window the process picker showed, like <see cref="DesktopAdapter.StartAsync"/>.</summary>
    /// <exception cref="NotSupportedException">The target has no process id.</exception>
    /// <exception cref="InvalidOperationException">The process is gone or has no window.</exception>
    public Task StartAsync(AppTarget target, CancellationToken ct)
    {
        _window = _geometry.Find(target);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Brings the window to the front, waits until its picture stops changing, then asks the detector for its elements,
    /// or reuses the last ones found when the window looks the same. A reading where nothing was found is never reused.
    /// </summary>
    /// <exception cref="InvalidOperationException">The window is gone, minimized, off the screen or can't be brought to the front, or the screen can't be seen.</exception>
    public async Task<ScreenState> GetScreenStateAsync(CancellationToken ct)
    {
        if (_window == 0)
        {
            throw new InvalidOperationException("Call StartAsync first.");
        }

        try
        {
            // A screenshot copies what is on screen, so a window in front of the app would be sent to the model instead.
            await BringToFrontAsync(ct).ConfigureAwait(false);
            var bounds = _geometry.VisibleBounds(_window) ?? throw new InvalidOperationException(DesktopAdapter.WindowOffScreen);
            var title = _geometry.Title(_window);
            var png = await SettledScreenshotAsync(bounds, ct).ConfigureAwait(false);

            if (!_cache.TryGet(_window, bounds, png, _reuseThreshold, out var elements))
            {
                elements = await DetectAsync(title, bounds, png, ct).ConfigureAwait(false);

                // Only the window itself means the detection failed: /refresh, Find and steps must ask again, not reuse nothing.
                if (elements.Count > 1)
                {
                    _cache.Put(_window, bounds, png, elements);
                }
            }

            var state = new ScreenState(title, elements, png, []);
            _state = state;
            _windowBounds = bounds;
            return state;
        }
        catch (ScreenUnavailableException e)
        {
            throw new InvalidOperationException(e.Message, e);
        }
    }

    /// <summary>Clicks the centre of the element's box, or the point, after bringing the app to the front.</summary>
    /// <exception cref="ActionFailedException">The element isn't on the latest screen, or the point is outside the window.</exception>
    /// <exception cref="InvalidOperationException">No reading yet, or the window is gone, minimized or moved, or the screen can't be controlled.</exception>
    public Task ClickAsync(ActionTarget target, ClickKind kind, CancellationToken ct) => kind switch
    {
        ClickKind.Right => ClickAsync(target, MouseButton.Right, 1, ct),
        ClickKind.DoubleClick => ClickAsync(target, MouseButton.Left, 2, ct),
        _ => ClickAsync(target, MouseButton.Left, 1, ct),
    };

    /// <summary>Replaces the element's text: clicks it, selects all with Ctrl+A, then types. Empty text clears it. The text is never logged.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task TypeAsync(ActionTarget target, string text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(text);
        await ClickAsync(target, ClickKind.Left, ct).ConfigureAwait(false);
        await ActAsync(async () =>
        {
            await _screen.KeyAsync("ctrl+a", ct: ct).ConfigureAwait(false);
            if (text.Length == 0)
            {
                await _screen.KeyAsync("delete", ct: ct).ConfigureAwait(false);
            }
            else
            {
                // The text may be a filled-in secret, so only its length is logged.
                await _screen.TypeTextAsync(text, new TypeTextOptions(Sensitive: true), ct).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>Presses a key or combo such as <c>Enter</c> or <c>Ctrl+S</c> in the app, after bringing its window to the front.</summary>
    /// <exception cref="InvalidKeyComboException">The combo can't be parsed or isn't allowed. Nothing is pressed.</exception>
    /// <exception cref="InvalidOperationException">No reading yet, or the window is gone, minimized or moved, or the screen can't be controlled.</exception>
    public async Task PressKeyAsync(string keys, CancellationToken ct)
    {
        var (_, window) = LatestReading();
        await BeforeActingAsync(window, ct).ConfigureAwait(false);
        await ActAsync(() => _screen.KeyAsync(keys, ct: ct)).ConfigureAwait(false);
    }

    /// <summary>Scrolls the wheel over the centre of the element's box, or the point, after bringing the window to the front. Element 0 scrolls the window.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task ScrollAsync(ActionTarget target, int deltaY, int deltaX, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var point = DesktopAdapter.PointOf(state, window, target, orWindow: true);

        await BeforeActingAsync(window, ct).ConfigureAwait(false);
        await ActAsync(() => _screen.ScrollAsync(point.X, point.Y, deltaY, deltaX, ct)).ConfigureAwait(false);
    }

    /// <summary>Drags from one target's centre to the other's, after bringing the window to the front.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task DragAsync(ActionTarget source, ActionTarget destination, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var start = DesktopAdapter.PointOf(state, window, source);
        var end = DesktopAdapter.PointOf(state, window, destination);

        await BeforeActingAsync(window, ct).ConfigureAwait(false);
        await ActAsync(() => _screen.DragAsync(start.X, start.Y, end.X, end.Y, ct: ct)).ConfigureAwait(false);
    }

    /// <summary>Glides the pointer onto the target's centre and rests there, after bringing the window to the front.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task HoverAsync(ActionTarget target, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var point = DesktopAdapter.PointOf(state, window, target);

        await BeforeActingAsync(window, ct).ConfigureAwait(false);
        await ActAsync(() => _screen.MoveAsync(point.X, point.Y, ct)).ConfigureAwait(false);
    }

    /// <summary>VERA attaches to running apps; starting one comes with replay.</summary>
    public Task RestartAsync(CancellationToken ct) => throw new NotSupportedException("Restarting the app isn't supported yet.");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task ClickAsync(ActionTarget target, MouseButton button, int clicks, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var point = DesktopAdapter.PointOf(state, window, target);

        await BeforeActingAsync(window, ct).ConfigureAwait(false);
        await ActAsync(() => _screen.ClickAsync(point.X, point.Y, button, clicks, ct)).ConfigureAwait(false);
    }

    // Screenshots every 300 ms until two in a row look the same, or 3 s have passed: the model should see the screen after it changed, not during.
    private async Task<ReadOnlyMemory<byte>> SettledScreenshotAsync(ScreenRect bounds, CancellationToken ct)
    {
        var started = _time.GetTimestamp();
        var latest = await ScreenshotAsync(bounds, ct).ConfigureAwait(false);
        while (_time.GetElapsedTime(started) < SettleCap)
        {
            await Task.Delay(SettleStep, _time, ct).ConfigureAwait(false);
            var next = await ScreenshotAsync(bounds, ct).ConfigureAwait(false);
            var settled = ScreenSimilarity.AlmostSame(latest, next, ScreenSimilarity.DefaultThreshold);
            latest = next;
            if (settled)
            {
                break;
            }
        }

        return latest;
    }

    private async Task<ReadOnlyMemory<byte>> ScreenshotAsync(ScreenRect bounds, CancellationToken ct) =>
        (await _screen.ScreenshotAreaAsync(bounds.X, bounds.Y, bounds.Width, bounds.Height, ct).ConfigureAwait(false)).Png;

    private async Task<IReadOnlyList<UiElement>> DetectAsync(string title, ScreenRect bounds, ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        // One overall limit: retries and rate-limit waits inside the model client could otherwise hold the tester for many minutes.
        using var limit = new CancellationTokenSource(ReadLimit, _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        IReadOnlyList<DetectedElement> detected;
        try
        {
            detected = await _detector.DetectAsync(png, title, both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"The model took longer than {ReadLimit.TotalSeconds:0} s to find the elements. Try again, or pick a faster model in Settings.");
        }

        // The detector's boxes are in the screenshot's pixels; elements are on the screen, like UI Automation's.
        var raws = detected
            .Select(d => new RawElement(d.Role, d.Name, d.Bounds with { X = d.Bounds.X + bounds.X, Y = d.Bounds.Y + bounds.Y }, true, false, "", null))
            .ToList();
        return ElementNumbering.Number(title, bounds, raws)
            .Select(e => e with { Source = ElementSource.Vision, Locator = "vision:" + e.Locator })
            .ToList();
    }

    private (ScreenState State, ScreenRect Window) LatestReading() =>
        _state is { } state && _windowBounds is { } window
            ? (state, window)
            : throw new InvalidOperationException("Read the screen first.");

    // Before each action: the window must still be where the latest reading saw it, since clicks are mapped with that reading's screenshot.
    private async Task BeforeActingAsync(ScreenRect readBounds, CancellationToken ct)
    {
        await BringToFrontAsync(ct).ConfigureAwait(false);
        if (_geometry.VisibleBounds(_window) != readBounds)
        {
            throw new InvalidOperationException(DesktopAdapter.WindowMoved);
        }
    }

    // A minimized window sits off every monitor: a screenshot of it would only be black, and a click would miss it.
    private async Task BringToFrontAsync(CancellationToken ct)
    {
        if (_geometry.IsMinimized(_window))
        {
            throw new InvalidOperationException(DesktopAdapter.WindowMinimized);
        }

        if (await _geometry.BringToFrontAsync(_window, ct).ConfigureAwait(false))
        {
            await Task.Delay(RedrawTime, _time, ct).ConfigureAwait(false);
        }
    }

    // The input layer reports a locked or unusable screen as ScreenUnavailableException; callers get the same exception type as for reading.
    private static async Task ActAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (ScreenUnavailableException e)
        {
            throw new InvalidOperationException(e.Message, e);
        }
    }
}
