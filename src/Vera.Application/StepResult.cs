using Vera.Core;

namespace Vera.Application;

/// <summary>How one step went.</summary>
public enum StepOutcome
{
    /// <summary>The action was done, or the check held.</summary>
    Done,

    /// <summary>An expect check didn't hold: the app didn't do what the tester expected.</summary>
    CheckFailed,

    /// <summary>VERA couldn't do the step, e.g. no element with that name, the app closed, or the tester refused a risky click.</summary>
    NotDone,
}

/// <summary>One step of a run, as the tester sees it.</summary>
/// <param name="Number">The step's number, from 1.</param>
/// <param name="Step">The step as written; secret placeholders stay placeholders.</param>
/// <param name="Message">What happened, e.g. <c>typed into field "Search" (element 4)</c>.</param>
/// <param name="ScreenshotPath">The screen the step acted on, with its element boxed; null when the window couldn't be read.</param>
/// <param name="Duration">How long the step took, from reading the window to the end of its pause, and of the look at its effect when the run was asked for parts.</param>
/// <param name="Found">What the AI picked for each thing the step looked for, in order; empty when it looked for nothing.</param>
/// <param name="Parts">How each part of the step went; null when the run wasn't asked for them.</param>
public sealed record StepResult(
    int Number, StepCommand Step, StepOutcome Outcome, string Message, string? ScreenshotPath, TimeSpan Duration, IReadOnlyList<ElementLookup>? Found = null,
    IReadOnlyList<StepPart>? Parts = null)
{
    /// <summary>What went another way than planned in a step that is done all the same; null when nothing did. Never what was typed, and no words of the model.</summary>
    public string? Detour { get; init; }

    /// <summary>The step wasn't done because VERA didn't find what it should act on, or couldn't use it: nothing happened yet, and the app may have another way to the same thing.</summary>
    public bool CouldTryAnotherWay { get; init; }
}

/// <summary>What the AI picked for one thing a step looked for.</summary>
/// <param name="Description">What the step looked for, e.g. <c>the search button</c>.</param>
/// <param name="Element">The element it picked; null when it found none.</param>
/// <param name="Reason">The AI's reason.</param>
/// <param name="FromMemory">The element was remembered from an earlier run that passed (#37); the AI wasn't asked.</param>
/// <param name="WindowTitle">The window's title when it was looked for: in a browser, the site it is remembered for.</param>
/// <param name="Window">The window's place and size on the reading the element was found on (its element 0), in the elements' units; null when unknown.
/// A box the model drew is saved with it, so a replay or memory can put the box back where the window is then.</param>
public sealed record ElementLookup(string Description, UiElement? Element, string Reason, bool FromMemory = false, string WindowTitle = "", ScreenRect? Window = null);

/// <summary>A whole run: the steps up to the first one that wasn't done, and the verdict.</summary>
/// <param name="Verdict"><see cref="Verdict.Passed"/> when every step was done, <see cref="Verdict.Failed"/> when a check didn't hold,
/// <see cref="Verdict.Inconclusive"/> when VERA couldn't do a step.</param>
/// <param name="Folder">Where the run's screenshots are saved.</param>
/// <param name="StoppedBy">An error that ended the run partway, e.g. the model couldn't be reached; the verdict is then
/// <see cref="Verdict.Inconclusive"/> and <see cref="Steps"/> holds the steps finished before it. Null when the run wasn't stopped.</param>
/// <param name="StoppedByTester">The tester stopped the run (#47); the verdict is then <see cref="Verdict.Inconclusive"/> and
/// <see cref="Steps"/> holds the steps finished before the stop.</param>
public sealed record StepRunResult(Verdict Verdict, IReadOnlyList<StepResult> Steps, string Folder, Exception? StoppedBy = null, bool StoppedByTester = false)
{
    /// <summary>The last step that didn't seem to change anything, by the number the tester sees; null when there is none, or when the run wasn't asked for parts.</summary>
    public int? ChangedNothing { get; init; }
}
