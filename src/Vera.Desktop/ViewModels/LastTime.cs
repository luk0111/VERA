using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;

namespace Vera.Desktop.ViewModels;

/// <summary>How the same test went the time before.</summary>
internal static class LastTime
{
    /// <summary>The latest older run of the same saved test, or else of the same app and task, that the tester let end; null when there is none.</summary>
    public static PastTest? Find(PastTest now, IReadOnlyList<PastTest> past) => past
        .Where(t => t.When < now.When && !t.StoppedByTester
            && (now.SavedId is not null && t.SavedId is not null ? t.SavedId == now.SavedId : (t.App, t.Name) == (now.App, now.Name)))
        .MaxBy(t => t.When);

    public static string Say(PastTest now, PastTest before)
    {
        var (then, at) = (Stop(before), Stop(now));
        var passed = (Then: Passed(before), Now: Passed(now));
        var when = Words.When(before.When);
        var said = passed.Then == passed.Now && (passed.Now || then == at)
            ? $"Same as last time ({when})."
            : then is { } a && at is { } b && a.Number == b.Number ? $"Same step as last time ({when}), but for another reason."
            : $"Last time ({when}) it {(passed.Then ? "passed" : then is { } was ? $"stopped at step {was.Number}" : "didn't finish")}. "
                + $"Now it {(passed.Now ? "passes" : at is { } step ? $"stops at step {step.Number}" : "doesn't finish")}.";
        return Changed(now, before) ? $"{said} The steps have changed since." : said;
    }

    private static bool Passed(PastTest test) => test.Verdict == nameof(Verdict.Passed);

    // Numbered as the result page numbers it. A step that another way took the place of didn't end the test.
    private static (int Number, string Outcome)? Stop(PastTest test)
    {
        for (var i = 0; !Passed(test) && i < test.Steps.Count; i++)
        {
            if (test.Steps[i] is { Replaced: false, Outcome: nameof(StepOutcome.CheckFailed) or nameof(StepOutcome.NotDone) } step)
            {
                return (i + 1, step.Outcome);
            }
        }

        return null;
    }

    // A way VERA took by itself isn't the tester's change. The file keeps none of the planned steps after a replaced one, and doesn't say where the
    // other way ends, so steps differ only when they do both as planned and as they ended up.
    private static bool Changed(PastTest now, PastTest before) => Differ(Planned(now), Planned(before)) && Differ(Ended(now), Ended(before));

    // VERA writes some tests' later steps as it goes: a run that ended before that has only the first ones, which is no change.
    private static bool Differ((List<string> Steps, bool Partial) a, (List<string> Steps, bool Partial) b)
    {
        var compared = Math.Min(a.Steps.Count, b.Steps.Count);
        return !a.Steps.Take(compared).SequenceEqual(b.Steps.Take(compared))
            || (a.Steps.Count < b.Steps.Count && !a.Partial) || (b.Steps.Count < a.Steps.Count && !b.Partial);
    }

    // Up to the first step VERA replaced, that one too.
    private static (List<string>, bool) Planned(PastTest test)
    {
        var replaced = test.Steps.TakeWhile(s => !s.Replaced).Count();
        var cut = replaced < test.Steps.Count;
        return ([.. test.Steps.Take(replaced + 1).Select(s => s.Text)], cut || test.Unfinished);
    }

    private static (List<string>, bool) Ended(PastTest test) => ([.. test.Steps.Where(s => !s.Replaced).Select(s => s.Text)], test.Unfinished);
}
