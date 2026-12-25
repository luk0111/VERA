using SkiaSharp;

using Vera.Core;
using Vera.Vision;

namespace Vera.Llm.Tests;

public sealed class SetOfMarksTests
{
    private static readonly UiElement Window = new(0, "Window", "App", new ScreenRect(100, 100, 800, 600), true, "window");
    private static readonly UiElement Button = new(1, "Button", "OK", new ScreenRect(300, 300, 100, 40), true, "ok");

    [Fact]
    public void The_mark_is_drawn_where_the_element_is()
    {
        using var image = Decode(SetOfMarks.Draw(WhitePng(800, 600), [Window, Button]));

        // The button's top-left corner, relative to the window.
        image.GetPixel(200, 200).ShouldNotBe(SKColors.White);
    }

    // Above it first; at the top of the picture, or with another mark there, beside it; and on it when there is no room at all.
    [Theory]
    [InlineData(300, 300, 200, 190)]
    [InlineData(300, 100, 192, 8)]
    [InlineData(100, 100, 108, 8)]
    public void A_label_beside_the_element_leaves_it_free(int left, int top, int x, int y)
    {
        var line = Button with { Bounds = new ScreenRect(left, top, 100, 20) };

        using var image = Decode(SetOfMarks.Draw(SKBitmap.Decode(WhitePng(800, 600)), [Window, line], PixelMap.Identity, beside: true));

        // The digit is white too, and each system's font has it somewhere else.
        Enumerable.Range(x - 5, 11).ShouldContain(near => image.GetPixel(near, y) != SKColors.White);
        for (var inside = left - 100 + 3; inside < left - 3; inside++)
        {
            image.GetPixel(inside, top - 100 + 10).ShouldBe(SKColors.White);
        }
    }

    [Fact]
    public void A_label_doesnt_cover_the_element_above()
    {
        var above = Button with { Bounds = new ScreenRect(300, 280, 100, 18) };
        var below = Button with { Id = 2, Bounds = new ScreenRect(300, 300, 100, 18) };

        using var image = Decode(SetOfMarks.Draw(SKBitmap.Decode(WhitePng(800, 600)), [Window, above, below], PixelMap.Identity, beside: true));

        for (var x = 203; x < 297; x++)
        {
            image.GetPixel(x, 189).ShouldBe(SKColors.White);
        }
    }

    [Fact]
    public void The_window_itself_gets_no_mark()
    {
        using var image = Decode(SetOfMarks.Draw(WhitePng(800, 600), [Window]));

        image.Pixels.ShouldAllBe(p => p == SKColors.White);
    }

    [Fact]
    public void A_list_without_the_window_first_is_rejected()
    {
        Should.Throw<ArgumentException>(() => SetOfMarks.Draw(WhitePng(800, 600), [Button]));
    }

    internal static byte[] WhitePng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static SKBitmap Decode(byte[] png) => SKBitmap.Decode(png);

    [Theory]
    [InlineData(10, 14, 2)]
    [InlineData(80, 14, 2)]
    [InlineData(81, 11, 1)]
    [InlineData(250, 9, 1)]
    public void Marks_get_smaller_when_there_are_many(int marks, float fontSize, float strokeWidth)
    {
        SetOfMarks.MarkSize(marks).ShouldBe((fontSize, strokeWidth));
    }

    [Fact]
    public void A_profile_gives_80_elements_unless_it_says_otherwise()
    {
        new LlmProfile().MaxElements.ShouldBe(80);
    }
}
