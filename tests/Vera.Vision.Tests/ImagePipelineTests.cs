using SkiaSharp;

namespace Vera.Vision.Tests;

public sealed class ImagePipelineTests
{
    private static StepSpec Spec(string name, params (string Key, string Value)[] parameters) =>
        new(name, parameters.ToDictionary(p => p.Key, p => p.Value));

    [Fact]
    public void The_default_chain_only_resizes()
    {
        var result = ImagePipeline.Default.Run(Images.Png(2560, 1440));

        result.Stages.Select(s => s.Name).ShouldBe(["original", "Resize"]);
        (result.Final.Width, result.Final.Height).ShouldBe((1280, 720));
        result.Map.Total.ScaleX.ShouldBe(0.5);
    }

    [Fact]
    public void Stages_come_in_the_configured_order()
    {
        var pipeline = ImagePipeline.From([Spec("Grayscale"), Spec("Contrast", ("Amount", "2")), Spec("Resize", ("MaxWidth", "100"))]);

        var result = pipeline.Run(Images.Png(200, 100));

        result.Stages.Select(s => s.Name).ShouldBe(["original", "Grayscale", "Contrast", "Resize"]);
        result.Stages[2].Parameters["Amount"].ShouldBe("2");
        (result.Final.Width, result.Final.Height).ShouldBe((100, 50));
    }

    [Fact]
    public void An_empty_chain_gives_only_the_original()
    {
        var result = new ImagePipeline([]).Run(Images.Png(30, 20));

        result.Stages.ShouldHaveSingleItem().Name.ShouldBe("original");
        result.Map.Total.ShouldBe(PixelTransform.Identity);
    }

    [Fact]
    public void Filters_keep_the_map_identity() =>
        ImagePipeline.From([Spec("Grayscale"), Spec("Sharpen")]).Run(Images.Png(30, 20)).Map.Total.ShouldBe(PixelTransform.Identity);

    [Fact]
    public void Each_stage_is_a_png_of_its_own_size()
    {
        var result = ImagePipeline.From([Spec("Grayscale")]).Run(Images.Png(30, 20, SKColors.Red));

        using var original = Images.Decode(result.Stages[0].Png);
        using var grey = Images.Decode(result.Stages[1].Png);
        original.GetPixel(0, 0).ShouldBe(SKColors.Red);
        grey.GetPixel(0, 0).Red.ShouldBe(grey.GetPixel(0, 0).Green);
    }

    [Fact]
    public void Something_that_is_not_an_image_is_refused() =>
        Should.Throw<ArgumentException>(() => ImagePipeline.Default.Run(new byte[] { 1, 2, 3 }));
}
