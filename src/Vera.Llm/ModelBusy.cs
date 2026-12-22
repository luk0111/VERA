namespace Vera.Llm;

/// <summary>
/// Whether VERA is waiting to ask a busy model again, so a screen can say so instead of looking stuck.
/// One for the whole app. Safe to use from several threads.
/// </summary>
public sealed class ModelBusy(TimeProvider time)
{
    /// <summary>How <see cref="Now"/> starts when the provider's limit is why VERA waits.</summary>
    public const string LimitReached = "The model's limit per minute is reached";

    private (string Why, DateTimeOffset Until)? _wait;
    private readonly Lock _lock = new();

    /// <summary>For the tester, e.g. <c>The model is busy, trying again in 15 s</c>; null when VERA isn't waiting.</summary>
    public string? Now
    {
        get
        {
            lock (_lock)
            {
                return _wait is { } wait
                    ? FormattableString.Invariant($"{wait.Why}, trying again in {Math.Max(0, Math.Ceiling((wait.Until - time.GetUtcNow()).TotalSeconds)):0} s")
                    : null;
            }
        }
    }

    internal async Task WaitAsync(LlmRateLimitException error, TimeSpan delay, CancellationToken ct)
    {
        var why = error.Message == GeminiErrorHandler.RateLimitMessage ? LimitReached : "The model is busy";
        lock (_lock)
        {
            _wait = (why, time.GetUtcNow() + delay);
        }

        try
        {
            await Task.Delay(delay, time, ct).ConfigureAwait(false);
        }
        finally
        {
            lock (_lock)
            {
                _wait = null;
            }
        }
    }
}
