namespace Vera.Desktop.ViewModels;

/// <summary>What runs until it ends or the tester stops it: one test, or a whole row of them. A stop is always for all of it.</summary>
#pragma warning disable CA1001 // The two sources hold nothing to let go of: no timer, and what runs is over before the screen goes.
internal sealed class Running(AppViewModel app)
#pragma warning restore CA1001
{
    private readonly CancellationTokenSource _stop = new();
    private readonly CancellationTokenSource _over = new(); // Takes a question about it away.
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IDisposable? _esc;

    /// <summary>The tester stops it. Raised once, before the test hears of it.</summary>
    public event EventHandler? Stopping;

    public bool IsStopping { get; private set; }

    public CancellationToken Stopped => _stop.Token;

    /// <summary>Done when it is over and its page is shown.</summary>
    public Task Ended => _ended.Task;

    /// <summary>A test of it is over and couldn't be written to the past tests.</summary>
    public bool CouldntBeKept { get; set; }

    public void Stop()
    {
        if (IsStopping || _over.IsCancellationRequested)
        {
            return;
        }

        IsStopping = true;
        Stopping?.Invoke(this, EventArgs.Empty);
        _stop.Cancel();
    }

    /// <summary>Stops it when the tester says so. The question goes away when it ends first.</summary>
    /// <returns>True when it stops, also when it was stopping already.</returns>
    public async Task<bool> AskToStopAsync(string question, string yes)
    {
        if (IsStopping)
        {
            return true;
        }

        // One that stopped while the question waited for its turn needs no answer.
        var asked = new QuestionViewModel(question, yes, "Keep going") { Known = () => IsStopping ? Reply.Yes : null };
        if (await app.AskAsync(asked, _over.Token) != Reply.Yes)
        {
            return false;
        }

        Stop();
        return true;
    }

    /// <summary>Esc stops it wherever it is pressed, from now until it ends: also between two tests of a row.</summary>
    /// <returns>False when the system doesn't allow it.</returns>
    public async Task<bool> WatchEscAsync()
    {
        _esc ??= await app.Vera.WatchEscAsync(() => app.Post(Stop));
        return _esc is not null;
    }

    public async Task EndAsync()
    {
        _esc?.Dispose();
        await _over.CancelAsync();
        _ended.SetResult();
    }
}
