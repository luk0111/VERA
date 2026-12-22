using SkiaSharp;

using Vera.Core;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>
/// A window read with OCR in Pure Computer Vision, at the place and size a test picks. Every reading is new, so a box the locator drew isn't in it;
/// the locator draws boxes into the latest reading, and Remember puts a known box back when the window is as big as given, as ScreenAdapter does.
/// </summary>
internal sealed class DrawnBoxWindow
{
    private ScreenState _read;
    private ScreenState _latest;

    public DrawnBoxWindow(ScreenRect window, params UiElement[] lines)
    {
        Window = window;
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        _read = new ScreenState("Shop - cats", [new UiElement(0, "Window", "Shop - cats", window, true, "window", Source: ElementSource.Vision), .. lines], png.ToArray(), []);
        _latest = _read;
        Adapter.CanLocate.Returns(true);
        Adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => _latest = _read);
        Adapter.Latest.Returns(_ => _latest);
        Adapter.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "Not there.", false));
        Adapter.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "Not there.", false));
        Adapter.Remember(Arg.Any<UiElement>(), Arg.Any<int>(), Arg.Any<int>()).Returns(call =>
        {
            if (call.ArgAt<int>(1) != Window.Width || call.ArgAt<int>(2) != Window.Height)
            {
                return false;
            }

            Remembered.Add(call.ArgAt<UiElement>(0));
            Add(call.ArgAt<UiElement>(0));
            return true;
        });
    }

    public ILocatingAdapter Adapter { get; } = Substitute.For<ILocatingAdapter>();

    public ScreenRect Window { get; }

    /// <summary>The boxes put back with Remember, as they were given.</summary>
    public List<UiElement> Remembered { get; } = [];

    /// <summary>From now on the window shows these lines.</summary>
    public void Reads(params UiElement[] lines) => _read = _read with { Elements = [_read.Elements[0], .. lines] };

    /// <summary>The locator draws <paramref name="box"/> for <paramref name="what"/>: it becomes the latest reading's next element.</summary>
    public void Draws(string what, UiElement box)
    {
        Adapter.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => new LocateResult(Add(box), "Found it", false));
        Adapter.LocateAsync(what, Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<LocateHint?>(), Arg.Any<CancellationToken>())
            .Returns(_ => new LocateResult(Add(box), "Found it", false));
    }

    /// <summary>A box the model drew, as ScreenAdapter names it.</summary>
    public static UiElement Box(string role, string name, ScreenRect bounds) =>
        new(1, role, name, bounds, true, $"vision:{role}:{name}", Source: ElementSource.Vision);

    private UiElement Add(UiElement element)
    {
        var added = element with { Id = _latest.Elements.Count };
        _latest = _latest with { Elements = [.. _latest.Elements, added] };
        return added;
    }
}
