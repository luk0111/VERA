using Vera.Core;

namespace Vera.Application;

/// <summary>How a test ended, as people tell it apart.</summary>
public enum Ending
{
    Passed,

    /// <summary>A check didn't hold: the app did something else.</summary>
    Problem,

    /// <summary>VERA couldn't go on. That says nothing about the app.</summary>
    Unfinished,

    Stopped,
}

/// <summary>How a test ended, in the words of its result and of a report.</summary>
public static class EndingOf
{
    public static Ending Test(PastTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return test.StoppedByTester ? Ending.Stopped : test.Verdict switch
        {
            nameof(Verdict.Passed) => Ending.Passed,
            nameof(Verdict.Failed) => Ending.Problem,
            _ => Ending.Unfinished,
        };
    }

    public static string Headline(Ending ending) => ending switch
    {
        Ending.Passed => "Passed",
        Ending.Problem => "Found a problem",
        Ending.Stopped => "You stopped the test",
        _ => "VERA couldn't finish",
    };

    /// <summary>The sentence under the headline.</summary>
    public static string Details(PastTest test)
    {
        var ending = Test(test);
        var app = AppNames.Shown(test.App);
        return ending switch
        {
            Ending.Passed => $"{app} did what you expected.",
            Ending.Problem => test.Problem ?? $"{app} didn't do what you expected.",
            Ending.Stopped => $"VERA did {test.Steps.Count(s => s.Outcome == nameof(StepOutcome.Done))} of {test.Steps.Count} steps before that.",
            _ => $"{(test.Problem ?? "Something went wrong.").TrimEnd()} This doesn't mean {app} is broken.",
        };
    }
}
