using System.Diagnostics;

using Vera.Adapters.Mac;

namespace Vera.Adapters.Mac.Tests;

public sealed class MacScreenshotSourceTests
{
    [Fact]
    public void The_size_is_read_from_the_png_header()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x05, 0x00, 0, 0, 0x02, 0xD0];

        MacScreenshotSource.ReadPngSize(png).ShouldBe((1280, 720));
    }

    [Fact]
    public void Other_data_is_rejected() =>
        Should.Throw<InvalidDataException>(() => MacScreenshotSource.ReadPngSize(new byte[24]));

    [Fact]
    public void An_area_can_be_on_a_monitor_left_of_the_main_one() =>
        MacScreenshotSource.FormatArea(-100, 20, 300, 400).ShouldBe("-R-100,20,300,400");

    [Fact]
    public async Task A_finished_capture_returns_the_bytes_and_deletes_the_file()
    {
        var path = TempPng();

        var bytes = await MacScreenshotSource.RunAsync(WriteAfter(path, seconds: 0), path, TestContext.Current.CancellationToken);

        bytes.ShouldNotBeEmpty();
        File.Exists(path).ShouldBeFalse();
    }

    [Fact]
    public async Task A_stopped_capture_leaves_no_file_behind()
    {
        var path = TempPng();
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        await Should.ThrowAsync<OperationCanceledException>(MacScreenshotSource.RunAsync(WriteAfter(path, seconds: 2), path, stop.Token));

        // Long enough for a tool that was left running to write its file.
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        File.Exists(path).ShouldBeFalse();
    }

    private static string TempPng() => Path.Combine(Path.GetTempPath(), $"vera-test-{Guid.NewGuid():N}.png");

    // Stands in for screencapture: waits, then writes the file.
    private static ProcessStartInfo WriteAfter(string path, int seconds)
    {
        var start = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", $"/c \"ping -n {seconds + 1} 127.0.0.1 >nul & echo png> \"{path}\"\"")
            : new ProcessStartInfo("/bin/sh") { ArgumentList = { "-c", $"sleep {seconds}; echo png > '{path}'" } };
        start.UseShellExecute = false;
        start.RedirectStandardError = true;
        return start;
    }
}
