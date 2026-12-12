using SkiaSharp;

using Vera.Core;

namespace Vera.Application.Tests;

public sealed class ScreenTextReadingTests
{
    // The window is at (100, 50) on the screen; its screenshot is 400x300, the same size.
    private static readonly UiElement Window = new(0, "Window", "Shop - Sign in", new ScreenRect(100, 50, 400, 300), true, "window");
    private static readonly UiElement LogIn = new(1, "Button", "Log in", new ScreenRect(120, 70, 80, 30), true, "login");

    private readonly ITextReader _reader = Substitute.For<ITextReader>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lines_join_the_list_after_the_elements_in_screen_space()
    {
        ReaderSees(new ScreenText("Wrong password. Try again.", new ScreenRect(20, 100, 200, 16), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        var line = screen.Elements[^1];
        line.ShouldBe(new UiElement(2, TextLines.Role, "Wrong password. Try again.", new ScreenRect(120, 150, 200, 16), true, "Text:Wrong password. Try again.",
            "Wrong password. Try again.", ElementSource.Vision));
        TextLines.Is(line).ShouldBeTrue();
        screen.Texts.ShouldHaveSingleItem().Bounds.ShouldBe(new ScreenRect(120, 150, 200, 16));
    }

    [Fact]
    public async Task A_line_that_is_a_buttons_own_label_is_not_listed_twice()
    {
        ReaderSees(new ScreenText("Log in", new ScreenRect(30, 25, 40, 14), 0.9), new ScreenText("Forgot password?", new ScreenRect(20, 200, 120, 14), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(400), Ct);

        screen.Elements.Skip(1).Select(e => e.Name).ShouldBe(["Log in", "Forgot password?"]);
        screen.Texts.Count.ShouldBe(2);
    }

    [Fact]
    public async Task A_screenshot_bigger_than_the_window_is_scaled_to_it()
    {
        // A Retina screenshot: twice the window's size.
        ReaderSees(new ScreenText("Total: 42 lei", new ScreenRect(40, 200, 200, 32), 0.9));

        var screen = await ScreenTextReading.AddAsync(_reader, Screen(800), Ct);

        screen.Elements[^1].Bounds.ShouldBe(new ScreenRect(120, 150, 100, 16));
    }

    [Fact]
    public async Task Without_a_reader_or_when_reading_fails_the_screen_is_as_it_was()
    {
        var screen = Screen(400);
        (await ScreenTextReading.AddAsync(null, screen, Ct)).ShouldBeSameAs(screen);

        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<ScreenText>>(new InvalidOperationException("No OCR language is installed.")));
        (await ScreenTextReading.AddAsync(_reader, screen, Ct)).ShouldBeSameAs(screen);
    }

    [Fact]
    public async Task A_window_without_elements_or_a_screenshot_is_not_read()
    {
        await ScreenTextReading.AddAsync(_reader, new ScreenState("Shop", [Window, LogIn], ReadOnlyMemory<byte>.Empty, []), Ct);
        await ScreenTextReading.AddAsync(_reader, new ScreenState("Shop", [], Png(400, 300), []), Ct);

        await _reader.DidNotReceiveWithAnyArgs().ReadAsync(default, Ct);
    }

    private void ReaderSees(params ScreenText[] lines) =>
        _reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(lines);

    private static ScreenState Screen(int screenshotWidth) => new("Shop - Sign in", [Window, LogIn], Png(screenshotWidth, screenshotWidth * 3 / 4), []);

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
