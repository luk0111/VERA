namespace Vera.Replay;

/// <summary>
/// What a steps run did, saved as <c>run.json</c> next to its screenshots, so it can be replayed without the AI (#36).
/// Typed secrets stay as their <c>{{secret:name}}</c> placeholders, as in the step text; nothing typed is saved.
/// </summary>
/// <param name="App">The app's name, as the tester picked it.</param>
/// <param name="Verdict">Passed, Failed or Inconclusive.</param>
/// <param name="ReplayOf">The folder name of the run this one replayed; null for a run with the AI.</param>
/// <param name="Steps">Every step of the run, also those it never reached (their <see cref="StepRecord.Outcome"/> is null).</param>
/// <param name="ProposedByVera">The AI proposed the steps: VERA's never-do rules apply, in replays too.</param>
public sealed record RunRecord(
    string App,
    string WindowTitle,
    DateTimeOffset Started,
    string Verdict,
    IReadOnlyList<StepRecord> Steps,
    string? ReplayOf = null,
    bool ProposedByVera = false);

/// <param name="Step">The step as written, e.g. <c>click the search button</c>.</param>
/// <param name="Outcome">Done, CheckFailed or NotDone; null when the run stopped before it.</param>
/// <param name="Found">What the AI picked for each thing the step looked for, in the order looked for (a drag looks for two).</param>
/// <param name="Screenshot">The step's screenshot, in the run's folder; null when there is none.</param>
public sealed record StepRecord(int Number, string Step, string? Outcome, string? Message, IReadOnlyList<FoundRecord> Found, string? Screenshot);

/// <param name="Description">What the step looked for, e.g. <c>the search button</c>.</param>
/// <param name="Element">The element the AI picked; null when it found none.</param>
/// <param name="Reason">The AI's reason, as it gave it.</param>
public sealed record FoundRecord(string Description, ElementRecord? Element, string Reason);

/// <summary>Enough of an element to find it again on a later screen: its kind, name, locator and place.</summary>
/// <param name="Occurrence">Which of the elements sharing <paramref name="Locator"/> it was, counting from 1.</param>
public sealed record ElementRecord(string Role, string Name, string Locator, int Occurrence, int X, int Y, int Width, int Height);
