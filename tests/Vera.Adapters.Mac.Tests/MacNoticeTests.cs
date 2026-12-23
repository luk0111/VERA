using System.Diagnostics;

using Microsoft.Extensions.Time.Testing;

namespace Vera.Adapters.Mac.Tests;

public sealed class MacNoticeTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromMinutes(1);

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"vera-notice-{Guid.NewGuid():N}");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Texts => new()
    {
        { "\" & do shell script \"x", "\" & (do shell script \"touch /tmp/x\") & \"" },
        { "-e", "-e beep" },
        { "--", "-" },
        { "Passed", "two\nlines\r\nand a \\ and 'quotes' $HOME `id`" },
        { "🙂 parolă", "Word · ș 👩‍👩‍👧" },
        { "", "" },
        { new string('x', 5000), string.Concat(Enumerable.Repeat("\"\n", 2500)) },
    };

    public void Dispose() => File.Delete(_file);

    [Theory]
    [MemberData(nameof(Texts))]
    public void Text_never_becomes_part_of_the_script(string title, string text)
    {
        var program = MacNotice.Program(title, text);

        (program.FileName, program.UseShellExecute, program.Arguments).ShouldBe(("/usr/bin/osascript", false, ""));

        // After -- nothing is an option, and before it nothing depends on the text.
        program.ArgumentList.TakeLast(3).ShouldBe(["--", title, text]);
        program.ArgumentList.SkipLast(3).ShouldBe(MacNotice.Program("a", "b").ArgumentList.SkipLast(3));
        program.ArgumentList.SkipLast(3).ShouldBe([
            "-e", "on run argv", "-e", "display notification (item -1 of argv) with title (item -2 of argv)", "-e", "end run"]);
    }

    // The same script, but it says what it was given instead of showing it.
    [Theory]
    [MemberData(nameof(Texts))]
    public async Task On_a_Mac_the_script_gets_the_text_as_it_is(string title, string text)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a Mac has osascript.");
        var program = MacNotice.Program(title, text);
        program.ArgumentList[3] = "return (item -2 of argv) & \"|\" & (item -1 of argv)";
        program.RedirectStandardOutput = true;

        using var process = Process.Start(program)!;
        var said = await process.StandardOutput.ReadToEndAsync(Ct);

        said.ShouldBe($"{title}|{text}\n");
    }

    [Fact]
    public async Task A_program_that_hangs_is_ended()
    {
        await new MacNotice().Start(Hanging(), TimeSpan.FromSeconds(1)).WaitAsync(Long / 2, Ct);

        IsRunning().ShouldBeFalse();
    }

    // Else a notification could still come when the next test runs already.
    [Fact]
    public async Task Cleared_means_that_it_never_comes()
    {
        var notice = new MacNotice();
        var shown = notice.Start(Hanging(), Long);
        await UntilRunningAsync();

        _ = notice.ClearAsync(Ct);

        await shown.WaitAsync(Long / 2, Ct);
        IsRunning().ShouldBeFalse();
    }

    [Fact]
    public async Task Another_one_takes_its_place()
    {
        var notice = new MacNotice();
        var first = notice.Start(Hanging(), Long);
        await UntilRunningAsync();

        await notice.Start(Missing, Long);

        await first.WaitAsync(Long / 2, Ct);
        IsRunning().ShouldBeFalse();
    }

    [Fact]
    public async Task Without_the_program_nothing_happens()
    {
        var notice = new MacNotice();

        await notice.Start(Missing, Long);

        _ = notice.ClearAsync(Ct);
        _ = notice.ClearAsync(Ct);
    }

    // A banner stays for about five seconds, and nothing takes it away.
    [Fact]
    public async Task Cleared_is_done_when_the_banner_is_gone()
    {
        var time = new FakeTimeProvider();
        var notice = new MacNotice(time);
        await notice.Start(Missing, Long);
        time.Advance(TimeSpan.FromSeconds(1));
        await notice.Start(Missing, Long);
        time.Advance(TimeSpan.FromSeconds(2));

        var gone = notice.ClearAsync(Ct);
        time.Advance(TimeSpan.FromSeconds(3.9));
        gone.IsCompleted.ShouldBeFalse();
        time.Advance(TimeSpan.FromSeconds(0.1));

        await gone.WaitAsync(Long / 2, Ct);
        notice.ClearAsync(Ct).IsCompletedSuccessfully.ShouldBeTrue();
    }

    [Fact]
    public void With_nothing_shown_there_is_nothing_to_wait_for() => new MacNotice().ClearAsync(Ct).IsCompletedSuccessfully.ShouldBeTrue();

    // Stop, and then Run again: the banner is still there.
    [Fact]
    public async Task Who_stops_waiting_waits_again_the_next_time()
    {
        var notice = new MacNotice(new FakeTimeProvider());
        await notice.Start(Missing, Long);
        using var stop = new CancellationTokenSource();
        var gone = notice.ClearAsync(stop.Token);

        await stop.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => gone.WaitAsync(Long / 2, Ct));
        notice.ClearAsync(Ct).IsCompleted.ShouldBeFalse();
    }

    private static ProcessStartInfo Missing => new(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}")) { UseShellExecute = false };

    // Stands in for osascript: says which process it is, then does nothing for a minute.
    private ProcessStartInfo Hanging()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "There VERA doesn't use this, and the stand-in needs a shell.");
        return new ProcessStartInfo("/bin/sh", ["-c", "echo $$ > \"$0.new\"; mv \"$0.new\" \"$0\"; exec sleep 60", _file]) { UseShellExecute = false };
    }

    private async Task UntilRunningAsync()
    {
        for (var i = 0; i < 1000 && !File.Exists(_file); i++)
        {
            await Task.Delay(10, Ct);
        }

        IsRunning().ShouldBeTrue();
    }

    private bool IsRunning()
    {
        try
        {
            using var process = Process.GetProcessById(int.Parse(File.ReadAllText(_file), System.Globalization.CultureInfo.InvariantCulture));
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
