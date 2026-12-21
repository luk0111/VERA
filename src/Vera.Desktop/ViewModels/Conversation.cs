using Vera.Application;

namespace Vera.Desktop.ViewModels;

/// <summary>What the tester and VERA say while a test is made and runs. It is saved with the result. Can be used from any thread.</summary>
public sealed class Conversation(IEnumerable<TalkLine>? before = null)
{
    private readonly Lock _lock = new();
    private readonly List<TalkLine> _lines = [.. before ?? []];

    /// <summary>A line was added. Raised on the thread that said it.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<TalkLine> Lines
    {
        get
        {
            lock (_lock)
            {
                return [.. _lines];
            }
        }
    }

    public void Tester(string text) => Add(byVera: false, text);

    public void Vera(string text) => Add(byVera: true, text);

    /// <summary>E.g. <c>1. click Insert</c>, one step on each line.</summary>
    internal static string Numbered(IEnumerable<StepCommand> steps, int first = 1) => string.Join('\n', steps.Select((s, i) => $"{first + i}. {s}"));

    private void Add(bool byVera, string text)
    {
        lock (_lock)
        {
            _lines.Add(new TalkLine(byVera, text.Trim(), DateTimeOffset.Now));
        }

        // Outside the lock: whoever listens reads the lines, maybe on another thread.
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
