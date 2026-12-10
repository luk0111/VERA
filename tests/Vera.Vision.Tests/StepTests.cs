using SkiaSharp;

using Vera.Vision.Steps;

namespace Vera.Vision.Tests;

public sealed class StepTests
{
    public static TheoryData<string> AllSteps => [.. StepFactory.Names];

    [Fact]
    public void A_wide_image_is_scaled_to_1280()
    {
        using var image = Images.Filled(2560, 1440, SKColors.White);

        var output = new ResizeStep(1280).Apply(image);

        using var result = output.Image;
        (result.Width, result.Height).ShouldBe((1280, 720));
        output.Transform.ShouldBe(new PixelTransform(0.5, 0.5, 0, 0));
    }

    [Theory]
    [InlineData(800, 600)]
    [InlineData(1, 1)]
    public void A_small_image_is_not_enlarged(int width, int height)
    {
        using var image = Images.Filled(width, height, SKColors.White);

        var output = new ResizeStep(1280).Apply(image);

        using var result = output.Image;
        (result.Width, result.Height).ShouldBe((width, height));
        output.Transform.ShouldBe(PixelTransform.Identity);
    }

    [Fact]
    public void Grayscale_makes_red_grey()
    {
        using var image = Images.Filled(4, 3, SKColors.Red);

        var output = new GrayscaleStep().Apply(image);

        using var result = output.Image;
        var pixel = result.GetPixel(1, 1);
        pixel.Red.ShouldBe(pixel.Green);
        pixel.Green.ShouldBe(pixel.Blue);
        (result.Width, result.Height).ShouldBe((4, 3));
        output.Transform.ShouldBe(PixelTransform.Identity);
    }

    [Fact]
    public void Contrast_1_changes_nothing()
    {
        using var image = Images.Filled(2, 2, new SKColor(100, 120, 140));

        using var result = new ContrastStep(1).Apply(image).Image;

        result.GetPixel(0, 0).ShouldBe(new SKColor(100, 120, 140));
    }

    [Fact]
    public void Contrast_2_pushes_grey_apart()
    {
        using var dark = Images.Filled(2, 2, new SKColor(100, 100, 100));
        using var light = Images.Filled(2, 2, new SKColor(160, 160, 160));

        using var darker = new ContrastStep(2).Apply(dark).Image;
        using var lighter = new ContrastStep(2).Apply(light).Image;

        darker.GetPixel(0, 0).Red.ShouldBeLessThan((byte)100);
        lighter.GetPixel(0, 0).Red.ShouldBeGreaterThan((byte)160);
    }

    [Fact]
    public void Sharpen_0_changes_nothing()
    {
        using var image = Images.Filled(5, 5, SKColors.White);
        image.SetPixel(2, 2, SKColors.Black);

        using var result = new SharpenStep(0).Apply(image).Image;

        result.GetPixel(2, 2).ShouldBe(SKColors.Black);
        result.GetPixel(1, 2).ShouldBe(SKColors.White);
    }

    [Fact]
    public void Sharpen_makes_an_edge_stronger()
    {
        using var image = Images.Filled(6, 6, new SKColor(200, 200, 200));
        for (var y = 0; y < 6; y++)
        {
            for (var x = 3; x < 6; x++)
            {
                image.SetPixel(x, y, new SKColor(100, 100, 100));
            }
        }

        using var result = new SharpenStep(1).Apply(image).Image;

        result.GetPixel(2, 3).Red.ShouldBeGreaterThan((byte)200);
        result.GetPixel(3, 3).Red.ShouldBeLessThan((byte)100);
    }

    [Theory]
    [MemberData(nameof(AllSteps))]
    public void A_step_never_changes_its_input(string name)
    {
        using var image = Images.Filled(2000, 10, new SKColor(100, 50, 200));
        image.SetPixel(5, 5, SKColors.Black);
        var before = image.Bytes;

        using var result = StepFactory.Create(new StepSpec(name, new Dictionary<string, string>())).Apply(image).Image;

        image.Bytes.ShouldBe(before);
    }
}
