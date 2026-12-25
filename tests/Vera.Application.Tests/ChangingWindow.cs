using SkiaSharp;

using Vera.Core;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>
/// A window read with OCR whose every picture is new, as with a blinking cursor. So no reading has the boxes drawn on the one before, and no answer is
/// reused, as in ScreenAdapter. It is its own text reader: the lines of the latest reading.
/// </summary>
/// <param name="read">What each reading shows, counted from 1: the window and its lines, placed from the window's corner.</param>
/// <param name="answer">The locator's answer to each question, counted from 1, on the latest reading; a box it draws joins that reading.</param>
internal sealed class ChangingWindow(
    Func<int, (ScreenRect Window, (string Text, ScreenRect Bounds)[] Lines)> read, Func<int, ScreenState, LocateResult> answer) : ILocatingAdapter, ITextReader
{
    private IReadOnlyList<ScreenText> _lines = [];

    public int Readings { get; private set; }

    /// <summary>How often the model was asked where something is.</summary>
    public int Questions { get; private set; }

    public ScreenState? Latest { get; private set; }

    public bool CanLocate => true;

    public bool ListedByModel => false;

    public static LocateResult NotThere { get; } = new(null, "Not there.", GaveUp: false);

    public static LocateResult GaveUp { get; } = new(null, "Too blurry.", GaveUp: true);

    public static LocateResult Found(UiElement element) => new(element, "Found it", GaveUp: false);

    public Task<ScreenState> GetScreenStateAsync(CancellationToken ct)
    {
        var (window, lines) = read(++Readings);
        _lines = [.. lines.Select(l => new ScreenText(l.Text, l.Bounds, 0.9))];
        Latest = new ScreenState(
            "Shop - cats",
            [
                new UiElement(0, "Window", "Shop - cats", window, true, "window", Source: ElementSource.Vision),
                .. lines.Select((l, i) => new UiElement(
                    i + 1, VisionRoles.ReadText, l.Text, l.Bounds with { X = l.Bounds.X + window.X, Y = l.Bounds.Y + window.Y }, true, $"vision:ReadText:{l.Text}", l.Text, ElementSource.Vision)),
            ],
            Picture(window, Readings),
            []);
        return Task.FromResult(Latest);
    }

    public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct) => Task.FromResult(_lines);

    public Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, CancellationToken ct) => LocateAsync(what, care, wantsField, null, ct);

    public Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, LocateHint? hint, CancellationToken ct)
    {
        var located = answer(++Questions, Latest!);
        return Task.FromResult(located.Element is { } found && !Latest!.Elements.Contains(found) ? located with { Element = Add(found) } : located);
    }

    public bool Remember(UiElement element, int windowWidth, int windowHeight)
    {
        var window = Latest!.Elements[0].Bounds;
        if (window.Width != windowWidth || window.Height != windowHeight)
        {
            return false;
        }

        Add(element);
        return true;
    }

    public UiElement? Narrow(UiElement element, string what) => null;

    public Task StartAsync(AppTarget target, CancellationToken ct) => Task.CompletedTask;

    public Task<bool> HasChangedAsync(ScreenRect area, CancellationToken ct) => Task.FromResult(false);

    public Task ClickAsync(ActionTarget target, ClickKind kind, CancellationToken ct) => throw new NotSupportedException();

    public Task TypeAsync(ActionTarget target, string text, CancellationToken ct) => throw new NotSupportedException();

    public Task TypeAtFocusAsync(string text, CancellationToken ct) => throw new NotSupportedException();

    public Task PressKeyAsync(string keys, CancellationToken ct) => throw new NotSupportedException();

    public Task ScrollAsync(ActionTarget target, int deltaY, int deltaX, CancellationToken ct) => throw new NotSupportedException();

    public Task DragAsync(ActionTarget source, ActionTarget destination, CancellationToken ct) => throw new NotSupportedException();

    public Task HoverAsync(ActionTarget target, CancellationToken ct) => throw new NotSupportedException();

    public Task RestartAsync(CancellationToken ct) => throw new NotSupportedException();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private UiElement Add(UiElement element)
    {
        var added = element with { Id = Latest!.Elements.Count };
        Latest = Latest with { Elements = [.. Latest.Elements, added] };
        return added;
    }

    // As big as the window; the reading's number is its first pixel.
    private static byte[] Picture(ScreenRect window, int reading)
    {
        using var bitmap = new SKBitmap(window.Width, window.Height);
        bitmap.Erase(SKColors.White);
        bitmap.SetPixel(0, 0, new SKColor((byte)reading, 0, 0));
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
