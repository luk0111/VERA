using Microsoft.Extensions.Time.Testing;

using Vera.Core;
using Vera.Vision.Frames;

namespace Vera.Vision.Tests;

public sealed class FrameTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-frames-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void A_frame_has_a_png_per_stage_and_the_sent_image()
    {
        var frame = Sink().Write(Draft()).ShouldNotBeNull();

        Directory.GetFiles(frame).Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .ShouldBe(["00-original.png", "01-resize.png", "02-marks.png", "frame.json"]);
        FrameStore.Read(frame).ShouldNotBeNull().SentFile.ShouldBe("02-marks.png");
    }

    [Fact]
    public void Frame_json_is_written_last_and_whole()
    {
        var frame = Sink().Write(Draft()).ShouldNotBeNull();

        Directory.GetFiles(frame, "*.tmp").ShouldBeEmpty();
        var info = FrameStore.Read(frame).ShouldNotBeNull();
        info.Source.ShouldBe("model");
        info.WindowTitle.ShouldBe("Untitled - Notepad");
        info.CreatedAt.ShouldBe(_time.GetUtcNow());
        info.Stages.Select(s => s.Name).ShouldBe(["original", "Resize", "marks"]);
        info.Stages[1].Parameters["MaxWidth"].ShouldBe("1280");
        info.Map.ShouldBe(new PixelTransform(0.5, 0.5, 0, 0));
        info.BoundariesOrigin.ShouldBe("uiTree");
        info.Boundaries.ShouldHaveSingleItem().ShouldBe(new FrameBoundary(3, "Button", "Save", new ScreenRect(10, 20, 80, 24)));
        info.Answer.ShouldBeNull();
    }

    [Fact]
    public void The_answer_is_added_later()
    {
        var sink = Sink();
        var frame = sink.Write(Draft()).ShouldNotBeNull();

        sink.SetAnswer(frame, new FrameAnswer("Click", 3, "It is the Save button"));

        FrameStore.Read(frame).ShouldNotBeNull().Answer.ShouldBe(new FrameAnswer("Click", 3, "It is the Save button"));
    }

    [Fact]
    public void Only_the_newest_frames_are_kept()
    {
        var sink = Sink(keep: 3);
        var written = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            written.Add(sink.Write(Draft()).ShouldNotBeNull());
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Directory.GetDirectories(_folder).Order(StringComparer.Ordinal).ShouldBe(written.Skip(2));
    }

    [Fact]
    public void Pruning_leaves_folders_that_are_not_frames_alone()
    {
        var other = Directory.CreateDirectory(Path.Combine(_folder, "00000000-my-notes")).FullName;
        var sink = Sink(keep: 1);

        sink.Write(Draft());
        sink.Write(Draft());

        Directory.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public void Two_frames_in_the_same_millisecond_get_different_folders()
    {
        var sink = Sink();

        sink.Write(Draft()).ShouldNotBe(sink.Write(Draft()));
    }

    [Fact]
    public void A_half_written_or_broken_frame_is_skipped()
    {
        var good = Sink().Write(Draft()).ShouldNotBeNull();
        var half = Directory.CreateDirectory(Path.Combine(_folder, "99999999-half")).FullName;
        File.WriteAllBytes(Path.Combine(half, "00-original.png"), Images.Png(2, 2));
        var broken = Directory.CreateDirectory(Path.Combine(_folder, "99999999-broken")).FullName;
        File.WriteAllText(Path.Combine(broken, "frame.json"), "{");

        FrameStore.List(_folder).ShouldHaveSingleItem().Folder.ShouldBe(good);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("""{ "name": "original", "file": null }""")]
    public void A_frame_with_a_broken_stage_is_skipped(string stage)
    {
        var frame = Sink().Write(Draft()).ShouldNotBeNull();
        var path = Path.Combine(frame, "frame.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        json["stages"]![0] = System.Text.Json.Nodes.JsonNode.Parse(stage);
        File.WriteAllText(path, json.ToJsonString());

        FrameStore.Read(frame).ShouldBeNull();
        FrameStore.List(_folder).ShouldBeEmpty();
    }

    [Fact]
    public void Frames_are_listed_newest_first()
    {
        var sink = Sink();
        var first = sink.Write(Draft() with { WindowTitle = "first" });
        _time.Advance(TimeSpan.FromMinutes(1));
        var second = sink.Write(Draft() with { WindowTitle = "second" });

        FrameStore.List(_folder).Select(f => f.Folder).ShouldBe([second, first]);
    }

    [Fact]
    public void A_frame_that_fails_halfway_leaves_no_folder()
    {
        var draft = Draft() with { Stages = [new StageImage("bad/name", new Dictionary<string, string>(), Images.Png(4, 2), 4, 2)] };

        Should.Throw<IOException>(() => Sink().Write(draft));

        Directory.GetDirectories(_folder).ShouldBeEmpty();
    }

    [Fact]
    public void Half_frames_left_from_before_are_pruned()
    {
        var orphan = Directory.CreateDirectory(Path.Combine(_folder, "20261208-145000-000-1")).FullName;
        File.WriteAllBytes(Path.Combine(orphan, "00-original.png"), Images.Png(2, 1));
        Directory.SetLastWriteTimeUtc(orphan, DateTime.UtcNow.AddMinutes(-5));
        var other = Directory.CreateDirectory(Path.Combine(_folder, "notes")).FullName;
        Directory.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddMinutes(-5));

        var frame = Sink().Write(Draft()).ShouldNotBeNull();

        Directory.Exists(orphan).ShouldBeFalse();
        Directory.Exists(other).ShouldBeTrue();
        Directory.Exists(frame).ShouldBeTrue();
    }

    [Fact]
    public void A_missing_folder_lists_no_frames() =>
        FrameStore.List(Path.Combine(_folder, "nope")).ShouldBeEmpty();

    [Fact]
    public void An_answer_for_a_pruned_frame_is_ignored() =>
        Should.NotThrow(() => Sink().SetAnswer(Path.Combine(_folder, "gone"), new FrameAnswer("Click", 1, "x")));

    private FolderFrameSink Sink(int keep = 100) => new(_folder, keep, _time);

    private static FrameDraft Draft() => new(
        FrameSources.Model,
        "Untitled - Notepad",
        [
            new StageImage("original", new Dictionary<string, string>(), Images.Png(4, 2), 4, 2),
            new StageImage("Resize", new Dictionary<string, string> { ["MaxWidth"] = "1280" }, Images.Png(2, 1), 2, 1),
        ],
        Images.Png(2, 1),
        new PixelTransform(0.5, 0.5, 0, 0),
        BoundaryOrigins.UiTree,
        [new FrameBoundary(3, "Button", "Save", new ScreenRect(10, 20, 80, 24))]);
}
