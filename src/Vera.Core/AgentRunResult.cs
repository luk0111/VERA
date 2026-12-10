namespace Vera.Core;

/// <summary>The outcome of one run of a test.</summary>
/// <param name="Reason">Why VERA reached this verdict, in plain language for the tester.</param>
/// <param name="Evidence">What on the screen the verdict rests on, checked by <see cref="EvidenceEvaluator"/>. Empty when there is none.</param>
public sealed record AgentRunResult(TestTask Test, Verdict Verdict, string Reason, IReadOnlyList<AgentStep> Steps, IReadOnlyList<Evidence>? Evidence = null)
{
    public IReadOnlyList<Evidence> Evidence { get; init; } = Evidence ?? [];
}