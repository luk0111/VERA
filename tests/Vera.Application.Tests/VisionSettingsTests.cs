using Microsoft.Extensions.Configuration;

using Vera.Vision;
using Vera.Vision.Frames;

namespace Vera.Application.Tests;

public sealed class VisionSettingsTests
{
    [Fact]
    public void The_reuse_threshold_defaults_and_can_be_set()
    {
        VisionSettings.ReadReuseThreshold(Config([])).ShouldBe(ScreenSimilarity.DefaultThreshold);
        VisionSettings.ReadReuseThreshold(Config(new() { ["Vision:Detection:ReuseThreshold"] = "4.5" })).ShouldBe(4.5);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("256")]
    [InlineData("lots")]
    public void A_reuse_threshold_outside_0_to_255_is_refused(string value) =>
        Should.Throw<VeraConfigurationException>(() => VisionSettings.ReadReuseThreshold(Config(new() { ["Vision:Detection:ReuseThreshold"] = value })));

    [Fact]
    public void No_vision_section_gives_the_default_chain() =>
        VisionSettings.ReadPipeline(Config([])).ShouldBeSameAs(ImagePipeline.Default);

    [Fact]
    public void Steps_are_read_in_order_with_their_parameters()
    {
        var pipeline = VisionSettings.ReadPipeline(Config(new()
        {
            ["Vision:Steps:0:Name"] = "Grayscale",
            ["Vision:Steps:1:Name"] = "Contrast",
            ["Vision:Steps:1:Amount"] = "2",
            ["Vision:Steps:2:Name"] = "Resize",
        }));

        pipeline.Steps.Select(s => s.Name).ShouldBe(["Grayscale", "Contrast", "Resize"]);
        pipeline.Steps[1].Parameters["Amount"].ShouldBe("2");
    }

    [Fact]
    public void More_than_ten_steps_keep_their_order()
    {
        var values = Enumerable.Range(0, 12).ToDictionary(i => $"Vision:Steps:{i}:Name", i => (string?)(i == 11 ? "Resize" : "Grayscale"));

        VisionSettings.ReadPipeline(Config(values)).Steps[^1].Name.ShouldBe("Resize");
    }

    [Fact]
    public void An_unknown_step_stops_startup() =>
        Should.Throw<VeraConfigurationException>(() => VisionSettings.ReadPipeline(Config(new() { ["Vision:Steps:0:Name"] = "Blurr" })))
            .Message.ShouldStartWith("Vision:");

    [Fact]
    public void A_step_without_a_name_stops_startup() =>
        Should.Throw<VeraConfigurationException>(() => VisionSettings.ReadPipeline(Config(new() { ["Vision:Steps:0:MaxWidth"] = "800" })))
            .Message.ShouldContain("no Name");

    [Fact]
    public void Frames_are_not_written_when_saving_is_off()
    {
        var folder = Path.Combine(Path.GetTempPath(), "vera-off-" + Guid.NewGuid().ToString("N"));

        var sink = VisionSettings.ReadFrames(Config(new() { ["Vision:Frames:Save"] = "false", ["Vision:Frames:Folder"] = folder }), TimeProvider.System);

        sink.ShouldBeSameAs(NullFrameSink.Instance);
        Directory.Exists(folder).ShouldBeFalse();
    }

    [Fact]
    public void Frames_are_saved_by_default() =>
        VisionSettings.ReadFrames(Config([]), TimeProvider.System).ShouldBeOfType<FolderFrameSink>();

    [Theory]
    [InlineData("0")]
    [InlineData("many")]
    public void Keep_below_1_is_rejected(string keep) =>
        Should.Throw<VeraConfigurationException>(() => VisionSettings.ReadFrames(Config(new() { ["Vision:Frames:Keep"] = keep }), TimeProvider.System));

    [Fact]
    public void The_shared_settings_keep_todays_image()
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Vera.Cli/appsettings.json"))).Build();

        var pipeline = VisionSettings.ReadPipeline(config);

        pipeline.Steps.ShouldHaveSingleItem().Name.ShouldBe("Resize");
        pipeline.Steps[0].Parameters["MaxWidth"].ShouldBe("1280");
    }

    [Fact]
    public void A_local_chain_replaces_the_shared_one_whole()
    {
        // .NET merges arrays by index, so a shared Steps array would leak its parameters into a local chain.
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/Vera.Cli/appsettings.json")))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Vision:Steps:0:Name"] = "Grayscale", ["Vision:Steps:1:Name"] = "Resize" })
            .Build();

        VisionSettings.ReadPipeline(config).Steps.Select(s => s.Name).ShouldBe(["Grayscale", "Resize"]);
    }

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
