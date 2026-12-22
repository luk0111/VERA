namespace Vera.Application;

/// <summary>
/// One-off messages for the tester from parts of VERA that have no screen of their own, e.g. that this computer can't read text,
/// so the model lists the elements instead. The console app shows them once, after a read. One for the whole app. Safe to use from several threads.
/// </summary>
public sealed class TesterNotices
{
    private readonly Lock _lock = new();
    private readonly List<string> _waiting = [];
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>Keeps the message to show. A message told before is not shown again: each read may tell it anew.</summary>
    public void Tell(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        lock (_lock)
        {
            if (_told.Add(message))
            {
                _waiting.Add(message);
            }
        }
    }

    /// <summary>The messages not shown yet, oldest first; empty when there are none. Each is returned once.</summary>
    public IReadOnlyList<string> Take()
    {
        lock (_lock)
        {
            var waiting = _waiting.ToList();
            _waiting.Clear();
            return waiting;
        }
    }
}
