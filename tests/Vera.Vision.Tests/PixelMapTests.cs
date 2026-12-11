using Vera.Core;

namespace Vera.Vision.Tests;

public sealed class PixelMapTests
{
    [Fact]
    public void Identity_keeps_a_rect() =>
        PixelMap.Identity.ToProcessed(new ScreenRect(10, 20, 30, 40)).ShouldBe(new ScreenRect(10, 20, 30, 40));

    [Fact]
    public void Half_scale_halves_a_rect() =>
        PixelMap.Identity.Then(new PixelTransform(0.5, 0.5, 0, 0)).ToProcessed(new ScreenRect(100, 200, 50, 40))
            .ShouldBe(new ScreenRect(50, 100, 25, 20));

    [Fact]
    public void A_crop_then_a_scale_compose()
    {
        var map = PixelMap.Identity.Then(new PixelTransform(1, 1, 100, 50)).Then(new PixelTransform(0.5, 0.5, 0, 0));

        map.ToProcessed(new ScreenRect(300, 250, 100, 100)).ShouldBe(new ScreenRect(100, 100, 50, 50));
        map.ToOriginal(100, 100).ShouldBe((300, 250));
    }

    [Fact]
    public void A_scale_then_a_crop_compose()
    {
        // Half size, then cut 10 pixels off the left of the smaller image: 20 pixels of the original.
        var map = PixelMap.Identity.Then(new PixelTransform(0.5, 0.5, 0, 0)).Then(new PixelTransform(1, 1, 10, 0));

        map.ToProcessed(new ScreenRect(40, 0, 20, 20)).ShouldBe(new ScreenRect(10, 0, 10, 10));
        map.ToOriginal(10, 0).ShouldBe((40, 0));
    }

    [Fact]
    public void A_rect_outside_the_image_still_maps() =>
        PixelMap.Identity.Then(new PixelTransform(0.5, 0.5, 0, 0)).ToProcessed(new ScreenRect(-20, -10, 40, 20))
            .ShouldBe(new ScreenRect(-10, -5, 20, 10));

    [Fact]
    public void ToOriginal_of_ToProcessed_gives_the_rect_back()
    {
        var map = PixelMap.Identity.Then(new PixelTransform(0.5, 0.5, 0, 0));

        map.ToOriginal(map.ToProcessed(new ScreenRect(100, 200, 40, 20))).ShouldBe(new ScreenRect(100, 200, 40, 20));
    }

    [Fact]
    public void ToOriginal_scales_a_processed_rect_up() =>
        PixelMap.Identity.Then(new PixelTransform(0.5, 0.5, 0, 0)).ToOriginal(new ScreenRect(50, 100, 20, 10))
            .ShouldBe(new ScreenRect(100, 200, 40, 20));
}
