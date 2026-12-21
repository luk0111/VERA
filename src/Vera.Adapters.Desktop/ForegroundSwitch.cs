namespace Vera.Adapters.Desktop;

/// <summary>
/// Brings an app's window to the front and checks that it got there.
/// Windows only lets a process do this when it owns the window in front or got the last input. VERA's keystrokes go to its terminal's process,
/// so a plain request is often refused: the app's taskbar button flashes and the window stays behind. Each try here is stronger than the one before.
/// A minimized window is restored first, so the tester can leave the app minimized while they work in VERA, e.g. a full-screen Remote Desktop (#155).
/// </summary>
/// <param name="waitPerTry">How long Windows gets to switch windows after each try. 300 ms if not given.</param>
/// <param name="waitToRestore">How long a minimized window gets to come back. 2 s if not given: a busy app takes longer than a switch.</param>
/// <param name="restoreAnimation">How long Windows animates a restored window. 400 ms if not given (measured: about 250 ms).</param>
internal sealed class ForegroundSwitch(IForegroundApi api, TimeSpan? waitPerTry = null, TimeSpan? waitToRestore = null, TimeSpan? restoreAnimation = null)
{
    internal const string Refused = "VERA couldn't bring the app's window to the front. Click the window and try again.";

    internal const string NotRestored = "The app's window is minimized and VERA couldn't restore it. Restore it and try again.";

    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(25);

    private readonly TimeSpan _waitPerTry = waitPerTry ?? TimeSpan.FromMilliseconds(300);

    private readonly TimeSpan _waitToRestore = waitToRestore ?? TimeSpan.FromSeconds(2);

    private readonly TimeSpan _restoreAnimation = restoreAnimation ?? TimeSpan.FromMilliseconds(400);

    /// <returns>False when the app was already in front, true when it was brought there or restored.</returns>
    /// <exception cref="InvalidOperationException">Windows refused every try, e.g. the app runs as administrator and VERA doesn't.</exception>
    public async Task<bool> BringToFrontAsync(nint window, CancellationToken ct)
    {
        var restored = false;
        if (api.IsMinimized(window))
        {
            api.Restore(window);
            if (!await SoonAsync(() => !api.IsMinimized(window), _waitToRestore, ct).ConfigureAwait(false))
            {
                throw new InvalidOperationException(NotRestored);
            }

            // Until the animation ends, a screenshot shows the window still growing out of the taskbar.
            await Task.Delay(_restoreAnimation, ct).ConfigureAwait(false);
            restored = true;
        }

        if (api.IsInFront(window))
        {
            return restored;
        }

        Action[] tries =
        [
            () => api.Request(window),
            () =>
            {
                api.SendEmptyInput();
                api.Request(window);
            },
            () => api.RequestAttached(window),
        ];

        foreach (var attempt in tries)
        {
            attempt();
            if (await SoonAsync(() => api.IsInFront(window), _waitPerTry, ct).ConfigureAwait(false))
            {
                return true;
            }
        }

        throw new InvalidOperationException(Refused);
    }

    private static async Task<bool> SoonAsync(Func<bool> done, TimeSpan wait, CancellationToken ct)
    {
        for (var waited = TimeSpan.Zero; ; waited += CheckEvery)
        {
            if (done())
            {
                return true;
            }

            if (waited >= wait)
            {
                return false;
            }

            await Task.Delay(CheckEvery, ct).ConfigureAwait(false);
        }
    }
}
