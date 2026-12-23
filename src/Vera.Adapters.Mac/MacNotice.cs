using System.ComponentModel;
using System.Diagnostics;

namespace Vera.Adapters.Mac;

/// <summary>
/// A notification of macOS's own, through <c>osascript</c>: that also works when VERA was started from a terminal, where it is no app of its own.
/// Whatever fails is silent, as VERA's window says the same. Everything here is called on the window's thread and returns at once.
/// </summary>
#pragma warning disable CA1001 // The source holds only its timer, which goes when the time is up.
public sealed class MacNotice
#pragma warning restore CA1001
{
    private const string Tool = "/usr/bin/osascript";

    // It is done in a moment; one that takes longer hangs.
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(10);

    // How long macOS leaves a banner on the screen, about five seconds, and the moment it takes to come.
    private static readonly TimeSpan OnScreen = TimeSpan.FromSeconds(6);

    private readonly TimeProvider _time;
    private CancellationTokenSource? _stop;

    // When the last one was shown; null before the first.
    private long? _shown;

    public MacNotice()
        : this(TimeProvider.System)
    {
    }

    internal MacNotice(TimeProvider time) => _time = time;

    public void Show(string title, string text)
    {
        if (OperatingSystem.IsMacOS())
        {
            _ = Start(Program(title, text), Longest);
        }
    }

    /// <summary>The last notification doesn't come any more. One that is on the screen goes by itself: macOS lets no other program take it away.</summary>
    /// <returns>Done when it must be gone, six seconds after it was shown; at once when none was shown since then.</returns>
    public Task ClearAsync(CancellationToken ct)
    {
        _stop?.Cancel();
        var left = _shown is { } shown ? OnScreen - _time.GetElapsedTime(shown) : TimeSpan.Zero;
        return left > TimeSpan.Zero ? Task.Delay(left, _time, ct) : Task.CompletedTask;
    }

    /// <summary>The Mac's alert sound. Returns before it is over.</summary>
    public static void Chime()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        try
        {
            MacNative.NSBeep();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // The question is on the screen all the same.
        }
    }

    /// <summary>The title and the text are arguments, never part of the script. Counted from the end, so nothing that is put before them can move them.</summary>
    internal static ProcessStartInfo Program(string title, string text) => new(Tool,
    [
        "-e", "on run argv",
        "-e", "display notification (item -1 of argv) with title (item -2 of argv)",
        "-e", "end run",
        "--", title, text, // After -- also a text that starts with a minus is only a text.
    ])
    {
        UseShellExecute = false,
        RedirectStandardError = true, // Not in the terminal VERA was started from.
    };

    /// <summary>Runs the program in place of the last one, away from the window's thread.</summary>
    /// <returns>Done when the program is gone.</returns>
    internal Task Start(ProcessStartInfo program, TimeSpan longest)
    {
        _stop?.Cancel();
        _stop = new CancellationTokenSource(longest);
        _shown = _time.GetTimestamp();
        var stop = _stop.Token;
        return Task.Run(() => RunAsync(program, stop), CancellationToken.None);
    }

    private static async Task RunAsync(ProcessStartInfo program, CancellationToken stop)
    {
        if (stop.IsCancellationRequested)
        {
            return;
        }

        try
        {
            using var process = Process.Start(program)!;

            // Right where it is cleared, so also when VERA itself ends just after that.
            using var ended = stop.Register(() => End(process));
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // It couldn't be started.
        }
    }

    private static void End(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            // It ended by itself meanwhile.
        }
    }
}
