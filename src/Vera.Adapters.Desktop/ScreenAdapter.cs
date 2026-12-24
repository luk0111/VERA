using Vera.Core;
using Vera.Input;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Adapters.Desktop;

/// <summary>
/// Sees a running app's window only as a picture: a detector (a vision model) finds its elements in the screenshot,
/// numbered like the system adapters number theirs. Acts with the mouse and keyboard at the elements' box centres.
/// Uses no UI Automation or Accessibility tree, so it works on apps that have none, e.g. inside a remote desktop window.
/// The same code runs on Windows and macOS (the Mac project links this file); only <see cref="IWindowGeometry"/> differs.
/// </summary>
/// <remarks>
/// Units: the geometry's window bounds are in what <see cref="IScreen.ScreenshotAreaAsync"/> takes (Windows: pixels, macOS: points).
/// Elements, and the points clicks are given in, are in the screenshot's pixels: on a Retina Mac two per point, on Windows the same.
/// </remarks>
public sealed partial class ScreenAdapter : ILocatingAdapter
{
    internal const string WindowMinimized = "The app's window is minimized. Restore it and try again.";
    internal const string WindowMoved = "The window moved since VERA last looked at it. Read it again.";
    internal const string WindowOffScreen = "The window is off the screen. Move it fully onto the screen and try again.";

    /// <summary>How long the picture must stay the same before it counts as settled, e.g. after an animation.</summary>
    private static readonly TimeSpan SettleStep = TimeSpan.FromMilliseconds(300);

    /// <summary>A picture that never settles (a video, a spinner) is read as it is after this long.</summary>
    private static readonly TimeSpan SettleCap = TimeSpan.FromSeconds(3);

    /// <summary>The longest one model call may take to find a window's elements.</summary>
    internal static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(90);

    /// <summary>How long the system gets to redraw a window it just brought to the front.</summary>
    private static readonly TimeSpan RedrawTime = TimeSpan.FromMilliseconds(200);

    private readonly IScreen _screen;
    private readonly IElementDetector _detector;

    // Asks the model "where is X?" when the window was read with OCR; null when the model lists the elements itself.
    private readonly IElementLocator? _locator;
    private readonly VisionReadingCache _cache;

    // Which of the cache's readings the latest state is, so the model's answers are kept and reused for that picture only.
    private long _reading;
    private readonly double _reuseThreshold;
    private readonly IWindowGeometry _geometry;
    private readonly TimeProvider _time;
    private nint _window;

    // The latest reading: the window in its screenshot's pixels (clicks are mapped with it) and in the geometry's units ("the window moved" is checked with it).
    private ScreenState? _state;
    private IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> _words = new Dictionary<int, IReadOnlyList<TextPiece>>();
    private bool _listedByModel;
    private ScreenRect? _windowPixels;
    private ScreenRect? _windowBounds;

    /// <param name="locator">Finds one element by asking "where is X?"; null when the detector's model lists the elements.</param>
    /// <param name="reuseThreshold">How different a window's picture may be from the cached one and still reuse its elements, as in <see cref="ScreenSimilarity.AlmostSame"/>.</param>
    internal ScreenAdapter(IScreen screen, IElementDetector detector, IElementLocator? locator, VisionReadingCache cache, double reuseThreshold, IWindowGeometry geometry, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(time);
        _screen = screen;
        _detector = detector;
        _locator = locator;
        _cache = cache;
        _reuseThreshold = reuseThreshold;
        _geometry = geometry;
        _time = time;
    }

    /// <summary>Attaches to the window the process picker showed, the same one the system adapter picks.</summary>
    /// <exception cref="NotSupportedException">The target has no process id.</exception>
    /// <exception cref="InvalidOperationException">The process is gone or has no window.</exception>
    public Task StartAsync(AppTarget target, CancellationToken ct)
    {
        Release();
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
            var bounds = _geometry.VisibleBounds(_window) ?? throw new InvalidOperationException(WindowOffScreen);
            var title = _geometry.Title(_window);
            var frame = await SettledScreenshotAsync(bounds, ct).ConfigureAwait(false);
            var png = (ReadOnlyMemory<byte>)frame.Png;
            var pixels = InImagePixels(bounds, frame);

            IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> words;
            bool listedByModel;
            if (_cache.TryGet(_window, bounds, png, _reuseThreshold, out var elements, out var reading, out var keptWords, out var exact))
            {
                // Only a reading of lines read with OCR is kept as exact. Both come with the reading: another adapter may put a new one right after.
                words = keptWords;
                listedByModel = _locator is null || !exact;
            }
            else
            {
                (elements, listedByModel, words) = await DetectAsync(title, pixels, png, ct).ConfigureAwait(false);
                listedByModel |= _locator is null;

                // Only the window itself means the detection failed: /refresh, Find and steps must ask again, not reuse nothing.
                // Read with OCR, a window may truly have no text (icons only, a login splash): the locator still finds things on it.
                // Listed by the model because OCR couldn't run, nothing is a failed reading again.
                // Read with OCR, the reading and the model's answers about it count only for the very same picture: "Total: 41" and "Total: 42" look almost the same.
                var ocr = !listedByModel;
                reading = elements.Count > 1 || ocr ? _cache.Put(_window, bounds, png, elements, words, exact: ocr) : 0;
            }

            var state = new ScreenState(title, elements, png, []);
            _state = state;
            _words = words;
            _listedByModel = listedByModel;
            _reading = reading;
            _windowPixels = pixels;
            _windowBounds = bounds;
            return state;
        }
        catch (ScreenUnavailableException e)
        {
            throw new InvalidOperationException(e.Message, e);
        }
    }

    /// <summary>Whether a part of the window looks other than in the latest reading, after bringing the window to the front.</summary>
    /// <inheritdoc cref="PressKeyAsync" path="/exception"/>
    public async Task<bool> HasChangedAsync(ScreenRect area, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(area);
        var (state, window) = LatestReading();
        await BeforeActingAsync(ct).ConfigureAwait(false);
        ScreenFrame? frame = null;
        await ActAsync(async () => frame = await ScreenshotAsync(_windowBounds!, ct).ConfigureAwait(false)).ConfigureAwait(false);
        return ScreenSimilarity.LooksOther(state.ScreenshotPng, frame!.Png, area with { X = area.X - window.X, Y = area.Y - window.Y }, window.Width);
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
        await ActAsync(() => ReplaceTextAsync(text, ct)).ConfigureAwait(false);
    }

    /// <summary>Types where the focus is, after bringing the window to the front. Nothing is clicked or selected. The text is never logged.</summary>
    /// <inheritdoc cref="PressKeyAsync" path="/exception"/>
    public async Task TypeAtFocusAsync(string text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(text);
        _ = LatestReading();
        await BeforeActingAsync(ct).ConfigureAwait(false);
        if (text.Length > 0)
        {
            await ActAsync(() => TypeTextAsync(text, ct)).ConfigureAwait(false);
        }
    }

    // In the field that has the focus.
    private async Task ReplaceTextAsync(string text, CancellationToken ct)
    {
        await _screen.KeyAsync("ctrl+a", ct: ct).ConfigureAwait(false);
        if (text.Length == 0)
        {
            await _screen.KeyAsync("delete", ct: ct).ConfigureAwait(false);
        }
        else
        {
            await TypeTextAsync(text, ct).ConfigureAwait(false);
        }
    }

    // The text may be a filled-in secret, so only its length is logged.
    private Task TypeTextAsync(string text, CancellationToken ct) => _screen.TypeTextAsync(text, new TypeTextOptions(Sensitive: true), ct);

    /// <summary>Presses a key or combo such as <c>Enter</c> or <c>Ctrl+S</c> in the app, after bringing its window to the front.</summary>
    /// <exception cref="InvalidKeyComboException">The combo can't be parsed or isn't allowed. Nothing is pressed.</exception>
    /// <exception cref="InvalidOperationException">No reading yet, or the window is gone, minimized or moved, or the screen can't be controlled.</exception>
    public async Task PressKeyAsync(string keys, CancellationToken ct)
    {
        _ = LatestReading();
        await BeforeActingAsync(ct).ConfigureAwait(false);
        await ActAsync(() => _screen.KeyAsync(keys, ct: ct)).ConfigureAwait(false);
    }

    /// <summary>Scrolls the wheel over the centre of the element's box, or the point, after bringing the window to the front. Element 0 scrolls the window.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task ScrollAsync(ActionTarget target, int deltaY, int deltaX, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var point = ClickPoint.For(state, window, target, orWindow: true);

        await BeforeActingAsync(ct).ConfigureAwait(false);
        await ActAsync(() => _screen.ScrollAsync(point.X, point.Y, deltaY, deltaX, ct)).ConfigureAwait(false);
    }

    /// <summary>Drags from one target's centre to the other's, after bringing the window to the front.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task DragAsync(ActionTarget source, ActionTarget destination, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var start = ClickPoint.For(state, window, source);
        var end = ClickPoint.For(state, window, destination);

        await BeforeActingAsync(ct).ConfigureAwait(false);
        await ActAsync(() => _screen.DragAsync(start.X, start.Y, end.X, end.Y, ct: ct)).ConfigureAwait(false);
    }

    /// <summary>Glides the pointer onto the target's centre and rests there, after bringing the window to the front.</summary>
    /// <inheritdoc cref="ClickAsync(ActionTarget, ClickKind, CancellationToken)" path="/exception"/>
    public async Task HoverAsync(ActionTarget target, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var point = ClickPoint.For(state, window, target);

        await BeforeActingAsync(ct).ConfigureAwait(false);
        await ActAsync(() => _screen.MoveAsync(point.X, point.Y, ct)).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public ScreenState? Latest => _state;

    /// <inheritdoc/>
    public bool CanLocate => _locator is not null;

    /// <inheritdoc/>
    public bool ListedByModel => _listedByModel;

    /// <summary>
    /// Asks the locator where the element is on the latest reading's picture, with the read lines of text that might be it marked by their numbers.
    /// The same question on the same reading is answered from the cache, without the model, whether the element was found or not there;
    /// an answer where the model gave up is never kept. A box the model drew becomes a new numbered element.
    /// </summary>
    /// <exception cref="NotSupportedException">The model lists the elements itself (no locator).</exception>
    /// <exception cref="InvalidOperationException">No reading yet, or the model took too long.</exception>
    public Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, CancellationToken ct) =>
        LocateAsync(what, care, wantsField, null, ct);

    /// <inheritdoc cref="LocateAsync(string, LocateCare, bool, CancellationToken)"/>
    public async Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, LocateHint? hint, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(what);
        if (_locator is null)
        {
            throw new NotSupportedException("Finding one element needs the window read with OCR.");
        }

        var (state, window) = LatestReading();
        // Told something else, the model may answer otherwise: a second look isn't answered from the first one.
        var key = $"{care}|{wantsField}|{what}|{hint?.Advice}|{hint?.Typing}|{hint?.Next}|{hint?.Careful}";
        var reading = _reading;

        // Only an answer about this very reading counts: another adapter may have read a newer picture of the window since.
        if (_cache.TryGetLocated(_window, reading, key, state.ScreenshotPng, out var known, out var why))
        {
            if (known is null)
            {
                return new LocateResult(null, why, false);
            }

            if (state.Elements.Contains(known))
            {
                return new LocateResult(known, "Found on this picture before.", false);
            }

            // Another adapter asked on this reading after this one read it: its box is the answer, and joins this reading once. The cache numbered it, so
            // only an element this adapter added before that numbering could have its number (then the model is asked again).
            if (state.Elements.All(e => e.Id != known.Id))
            {
                _state = state with { Elements = [.. state.Elements, known] };
                return new LocateResult(known, "Found on this picture before.", false);
            }
        }

        var matches = LocateCandidates.Match(state.Elements, what);

        // The numbers are the elements' own, so a picked number is the element; the boxes are in the picture's pixels, which start at the window's corner.
        var candidates = matches
            .Select(e => new LocateCandidate(e.Id, e.Name, e.Bounds with { X = e.Bounds.X - window.X, Y = e.Bounds.Y - window.Y }))
            .ToList();
        var shown = state.Elements
            .Where(e => e.Id >= 1)
            .Select(e => new LocateCandidate(e.Id, e.Name, e.Bounds with { X = e.Bounds.X - window.X, Y = e.Bounds.Y - window.Y }))
            .ToList();
        var question = new LocateQuestion(state.ScreenshotPng, state.WindowTitle, what, care, candidates, wantsField, shown, hint);

        using var limit = new CancellationTokenSource(ReadLimit, _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        LocateAnswer answer;
        try
        {
            answer = await _locator.LocateAsync(question, both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"The model took longer than {ReadLimit.TotalSeconds:0} s to find \"{what}\". Try again, or pick a faster model in Settings.");
        }

        UiElement? element;
        switch (answer)
        {
            case Picked picked:
                // The locator only answers numbers it marked; anything else would be a click somewhere unknown.
                element = matches.FirstOrDefault(e => e.Id == picked.Number);
                if (element is null)
                {
                    return new LocateResult(null, "The model picked a number that wasn't marked.", true) { Compared = answer.Compared };
                }

                break;

            case Boxed boxed:
                element = Append(state, reading, key, boxed.Element.Role, boxed.Element.Name, boxed.Element.Bounds with { X = boxed.Element.Bounds.X + window.X, Y = boxed.Element.Bounds.Y + window.Y });
                return new LocateResult(element, answer.Reason, false) { Compared = answer.Compared };

            case GaveUp gaveUp:
                return new LocateResult(null, gaveUp.Reason, true) { Compared = answer.Compared };

            default:
                _cache.AddNotThere(_window, reading, key, answer.Reason, state.ScreenshotPng);
                return new LocateResult(null, answer.Reason, false) { Compared = answer.Compared };
        }

        _cache.AddLocated(_window, reading, key, element);
        return new LocateResult(element, answer.Reason, false) { Compared = answer.Compared };
    }

    /// <inheritdoc/>
    public UiElement? Narrow(UiElement element, string what)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(what);
        if (element.Role != VisionRoles.ReadText || _state is not { } state || !_words.TryGetValue(element.Id, out var words)
            || state.Elements.FirstOrDefault(e => e.Id == element.Id && e.Role == VisionRoles.ReadText && e.Bounds == element.Bounds) is not { } line
            || LocateCandidates.NamedWords(line.Name, words, what) is not var (first, last))
        {
            return null;
        }

        var (start, end) = (words[first].Start, words[last].Start + words[last].Length);
        var named = words.Skip(first).Take(last - first + 1).Select(w => w.Bounds).ToList();
        var (left, top) = (named.Min(b => b.X), named.Min(b => b.Y));
        var bounds = new ScreenRect(left, top, named.Max(b => b.X + b.Width) - left, named.Max(b => b.Y + b.Height) - top);
        var name = line.Name[start..end];
        if (state.Elements.FirstOrDefault(e => e.Role == VisionRoles.ReadText && e.Name == name && e.Bounds == bounds) is { } known)
        {
            return known;
        }

        var occurrence = state.Elements.Count(e => e.Id >= 1 && e.Role == VisionRoles.ReadText && e.Name == name) + 1;
        var part = new UiElement(
            Reserve(state), VisionRoles.ReadText, name, bounds, line.IsEnabled, "vision:" + Locators.Counted($"{VisionRoles.ReadText}:{name}", occurrence), name,
            ElementSource.Vision, occurrence);
        _state = state with { Elements = [.. state.Elements, part] };
        return part;
    }

    /// <summary>Adds the element to the latest reading with the next number, when the window is as big as it was when the element was found.</summary>
    /// <param name="element">Its box is on the screen, in the screenshot's pixels, where the window is now.</param>
    /// <param name="windowWidth">The window's width when the element was found, in the screenshot's pixels.</param>
    /// <param name="windowHeight">The window's height when the element was found, in the screenshot's pixels.</param>
    public bool Remember(UiElement element, int windowWidth, int windowHeight)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (_state is not { } state || _windowPixels is not { } window || window.Width != windowWidth || window.Height != windowHeight)
        {
            return false;
        }

        var added = element with { Id = Reserve(state) };
        _state = state with { Elements = [.. state.Elements, added] };
        return true;
    }

    /// <summary>VERA attaches to running apps; starting one comes with replay.</summary>
    public Task RestartAsync(CancellationToken ct) => throw new NotSupportedException("Restarting the app isn't supported yet.");

    public ValueTask DisposeAsync()
    {
        Release();
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The window in the screenshot's pixels, placed at its bounds scaled the same way, so elements found in the picture keep their place on the screen.
    /// On Windows the screenshot is as big as the bounds (scale 1); on a Retina Mac twice as big as the bounds in points.
    /// </summary>
    internal static ScreenRect InImagePixels(ScreenRect bounds, ScreenFrame frame)
    {
        var scaleX = bounds.Width > 0 ? (double)frame.Width / bounds.Width : 1;
        var scaleY = bounds.Height > 0 ? (double)frame.Height / bounds.Height : 1;
        return new ScreenRect((int)Math.Round(bounds.X * scaleX), (int)Math.Round(bounds.Y * scaleY), frame.Width, frame.Height);
    }

    private void Release()
    {
        if (_window != 0)
        {
            _geometry.Release(_window);
            _window = 0;
        }
    }

    private async Task ClickAsync(ActionTarget target, MouseButton button, int clicks, CancellationToken ct)
    {
        var (state, window) = LatestReading();
        var point = ClickPoint.For(state, window, target);

        await BeforeActingAsync(ct).ConfigureAwait(false);
        await ActAsync(() => _screen.ClickAsync(point.X, point.Y, button, clicks, ct)).ConfigureAwait(false);
    }

    // Screenshots every 300 ms until two in a row look the same, or 3 s have passed: the model should see the screen after it changed, not during.
    private async Task<ScreenFrame> SettledScreenshotAsync(ScreenRect bounds, CancellationToken ct)
    {
        var started = _time.GetTimestamp();
        var latest = await ScreenshotAsync(bounds, ct).ConfigureAwait(false);
        while (_time.GetElapsedTime(started) < SettleCap)
        {
            await Task.Delay(SettleStep, _time, ct).ConfigureAwait(false);
            var next = await ScreenshotAsync(bounds, ct).ConfigureAwait(false);
            var settled = ScreenSimilarity.AlmostSame(latest.Png, next.Png, ScreenSimilarity.DefaultThreshold);
            latest = next;
            if (settled)
            {
                break;
            }
        }

        return latest;
    }

    private Task<ScreenFrame> ScreenshotAsync(ScreenRect bounds, CancellationToken ct) =>
        _screen.ScreenshotAreaAsync(bounds.X, bounds.Y, bounds.Width, bounds.Height, ct);

    // `window` is in the screenshot's pixels. ListedByModel: the model listed the elements because OCR couldn't run.
    // Words: where the words of each line read with OCR are, by the line's number, placed like the elements.
    private async Task<(IReadOnlyList<UiElement> Elements, bool ListedByModel, IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> Words)> DetectAsync(string title, ScreenRect window, ReadOnlyMemory<byte> png, CancellationToken ct)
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

        // The detector's boxes are in the screenshot's pixels; elements are placed where the window is, like the system adapters' elements.
        // A line of text read with OCR is its own value, so "expect the total contains 42" can be checked on it.
        var raws = detected
            .Select(d => new RawElement(
                d.Role, d.Name, d.Bounds with { X = d.Bounds.X + window.X, Y = d.Bounds.Y + window.Y }, true, false, "", d.Role == VisionRoles.ReadText ? d.Name : null))
            .ToList();
        var elements = ElementNumbering.Number(title, window, raws)
            .Select(e => e with { Source = ElementSource.Vision, Locator = "vision:" + e.Locator })
            .ToList();
        ScreenRect Placed(ScreenRect r) => r with { X = r.X + window.X, Y = r.Y + window.Y };
        var words = new Dictionary<int, IReadOnlyList<TextPiece>>();
        foreach (var e in elements.Where(e => e.Role == VisionRoles.ReadText))
        {
            if (detected.FirstOrDefault(d => d.Role == VisionRoles.ReadText && d.Name == e.Name && Placed(d.Bounds) == e.Bounds && d.Words is { Count: > 0 }) is { Words: { } found })
            {
                words[e.Id] = [.. found.Select(w => w with { Bounds = Placed(w.Bounds) })];
            }
        }

        return (elements, detected is ModelListedElements, words);
    }

    // A box the model drew, named like DetectAsync names them, e.g. "vision:Button:Close#2" for the second Close. The cache numbers it under its lock,
    // after every element of the reading, so another adapter on the same reading can't give its own box the same number; the latest state then
    // gets the reading's elements it didn't have yet, e.g. a box another adapter added.
    private UiElement Append(ScreenState state, long reading, string key, string role, string name, ScreenRect bounds)
    {
        var occurrence = state.Elements.Count(e => e.Id >= 1 && e.Role == role && e.Name == name) + 1;
        var drawn = new UiElement(
            0, role, name, bounds, IsEnabled: true, "vision:" + Locators.Counted($"{role}:{name}", occurrence), Source: ElementSource.Vision, Occurrence: occurrence);
        var (element, cached) = _cache.AddDrawn(_window, reading, key, drawn, state.Elements.Select(e => e.Id));
        var ids = state.Elements.Select(e => e.Id).ToHashSet();
        IEnumerable<UiElement> added = cached is null ? [element] : cached.Where(e => !ids.Contains(e.Id));
        _state = state with { Elements = [.. state.Elements, .. added] };
        return element;
    }

    // The next number for an element only this adapter keeps (a part of a line, a box put back): the cache keeps it from boxes other adapters draw on the reading.
    private int Reserve(ScreenState state) => _cache.Reserve(_window, _reading, state.Elements.Select(e => e.Id));

    // The window in pixels is what points are mapped with.
    private (ScreenState State, ScreenRect Window) LatestReading() =>
        _state is { } state && _windowPixels is { } window
            ? (state, window)
            : throw new InvalidOperationException("Read the screen first.");

    // Before each action: the window must still be where the latest reading saw it, since clicks are mapped with that reading's screenshot.
    private async Task BeforeActingAsync(CancellationToken ct)
    {
        await BringToFrontAsync(ct).ConfigureAwait(false);
        if (_geometry.VisibleBounds(_window) != _windowBounds)
        {
            throw new InvalidOperationException(WindowMoved);
        }
    }

    // A minimized window sits off every monitor: a screenshot of it would only be black, and a click would miss it.
    // On Windows, bringing it to the front restores it (#155); on macOS the geometry leaves it minimized and it is refused here.
    private async Task BringToFrontAsync(CancellationToken ct)
    {
        var brought = await _geometry.BringToFrontAsync(_window, ct).ConfigureAwait(false);
        if (_geometry.IsMinimized(_window))
        {
            throw new InvalidOperationException(WindowMinimized);
        }

        if (brought)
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
