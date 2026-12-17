using Vera.Application;
using Vera.Core;

namespace Vera.Desktop.ViewModels;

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

internal static class EndingOf
{
    public static Ending Test(PastTest test) => test.StoppedByTester ? Ending.Stopped : test.Verdict switch
    {
        nameof(Verdict.Passed) => Ending.Passed,
        nameof(Verdict.Failed) => Ending.Problem,
        _ => Ending.Unfinished,
    };

    public static string Headline(Ending ending) => ending switch
    {
        Ending.Passed => "Passed",
        Ending.Problem => "Found a problem",
        Ending.Stopped => "You stopped the test",
        _ => "VERA couldn't finish",
    };
}
