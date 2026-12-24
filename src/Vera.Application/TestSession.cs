using System.Text.Json;

using Vera.Core;
using Vera.Knowledge;
using Vera.Llm;

namespace Vera.Application;

/// <summary>The steps of a test the tester is about to run.</summary>
/// <param name="LookAgain">After these steps VERA looks at the app and writes the next ones (<see cref="StepProposal.More"/>).</param>
/// <param name="ProposedByVera">The AI wrote them and the tester didn't change them, so <see cref="RiskRules.NeverDo"/> applies.</param>
/// <param name="Sheet">What the model understood from the task; null when it didn't say.</param>
public sealed record TestPlan(IReadOnlyList<StepCommand> Steps, bool LookAgain, bool ProposedByVera, TaskSheet? Sheet = null)
{
    /// <summary><see cref="StepProposal.Note"/>, while the first two steps, which open the site, are as VERA wrote them.</summary>
    public string? Note { get; init; }
}

/// <param name="Result">Null when the step wasn't reached or didn't finish.</param>
public sealed record TestStep(StepCommand Step, StepResult? Result)
{
    /// <summary>It couldn't be done, and the steps after it do the test another way. The tester still sees it; the test run again goes without it.</summary>
    public bool Replaced { get; init; }
}

/// <summary>How a whole test went, also one that ran in several batches.</summary>
/// <param name="Problem">In the tester's words: what the check that failed saw, or why VERA couldn't go on. Null when the test passed or the tester stopped it.</param>
public sealed record TestResult(Verdict Verdict, bool StoppedByTester, IReadOnlyList<TestStep> Steps, string? Problem)
{
    /// <summary>The plan's sheet with what later parts of the test added to it, the secrets typed hidden; null when the model never wrote one.</summary>
    public TaskSheet? Sheet { get; init; }

    /// <summary>The test ended before its last steps were written: VERA was still going to look at the app and write more. Run alone, the steps there are may check nothing.</summary>
    public bool Unfinished { get; init; }
}

/// <summary>What a screen hears while a test runs. Called from the runner's thread. Steps are numbered from 1 through the whole test.</summary>
public interface ITestScreen
{
    void Activity(StepActivity activity);

    void Finished(StepResult result);

    /// <summary>VERA looks at the app again and writes the next steps.</summary>
    void LookingAgain();

    void MoreSteps(IReadOnlyList<StepCommand> steps);

    /// <summary>A step couldn't be done, and VERA goes on another way: the steps after it won't run, and those <see cref="MoreSteps"/> brings next take their place.</summary>
    /// <param name="failed">The step's number.</param>
    void AnotherWay(int failed);

    /// <summary>Asks the tester before something that may send, change or delete. VERA's window was brought to the front.</summary>
    /// <param name="ct">The tester stopped the test: nobody needs the answer.</param>
    Task<bool> AskAsync(string question, CancellationToken ct);
}

/// <summary>One test of one app: what to check becomes steps, the steps run, and how they went is remembered for the next question.</summary>
public interface ITestSession
{
    RunningAppInfo App { get; }

    /// <summary>E.g. <c>The model is busy, trying again in 15 s</c>; null when VERA isn't waiting for it.</summary>
    string? Waiting { get; }

    /// <summary>During <see cref="WriteStepsAsync"/>: the app was read, and the model is writing the steps.</summary>
    bool IsWriting { get; }

    /// <summary>Reads the app and asks the model for the steps. The proposal has a problem when the model's second try can't be used either, and no steps when it only answered.</summary>
    /// <exception cref="InvalidOperationException">The app's window can't be read; the message says why.</exception>
    Task<StepProposal> WriteStepsAsync(string what, CancellationToken ct);

    /// <summary>Runs the steps. It never throws because of the app or the model: <see cref="TestResult.Problem"/> says what happened.</summary>
    /// <param name="askBeforeRisky">Ask before clicks and keys that may send, change or delete something.</param>
    /// <param name="ct">The tester's stop.</param>
    Task<TestResult> RunAsync(TestPlan plan, ITestScreen screen, bool askBeforeRisky, CancellationToken ct);
}

/// <inheritdoc cref="ITestSession"/>
/// <param name="knowledge">What VERA knows about kinds of apps, so the model is told about this one and asked what it understood (<see cref="TaskSheet"/>);
/// null sends only the tester's words.</param>
public sealed class TestSession(
    ChatSession chat, ChatAppContextReader reader, StepRunner runner, RunningAppInfo app, ConfiguredModel model, IReadOnlyCollection<string> apiKeyNames, RiskRules? rules = null,
    UiKnowledge? knowledge = null)
    : ITestSession
{
    private static readonly JsonSerializerOptions TextsJson = new() { Encoder = ModelJson.Encoder };

    private readonly RiskRules _rules = rules ?? RiskRules.Default;
    private readonly StepRequest _steps = new(chat, apiKeyNames, rules);
    private volatile bool _isWriting;

    // The model asked something instead of writing steps, so what the tester writes next answers it.
    private bool _asked;

    // What the tester wrote before the model asked: an answer alone doesn't say that steps are wanted, and the model then forgets their forms.
    private string _what = "";

    // The site VERA opens instead of the steps the model wrote last, until the model is told that those never ran.
    private TestSite? _opensFirst;

    public RunningAppInfo App => app;

    public string? Waiting => runner.Busy?.Now;

    public bool IsWriting => _isWriting;

    public async Task<StepProposal> WriteStepsAsync(string what, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        _opensFirst = null;
        await ReadAppAsync(ct).ConfigureAwait(false);
        _isWriting = true;
        try
        {
            return await AskForStepsAsync(what, ct).ConfigureAwait(false);
        }
        finally
        {
            _isWriting = false;
        }
    }

    private async Task<StepProposal> AskForStepsAsync(string what, CancellationToken ct)
    {
        // In a window everything the tester writes is a test; the chat would also take it as a question.
        var answer = _asked ? $"The tester's answer to your question: {what.Trim()}\n" : "";
        _what = _asked ? _what : what.Trim();
        var message = $"{answer}Write the steps to test this in the app, with a check at the end: {_what}";
        if (knowledge is not null)
        {
            message = $"{message}\n{WhereToType(knowledge)}\n{TaskSheet.Request}";
        }

        var proposal = SiteFirst(
            await _steps.AskAsync(message, ct, asksForSheet: knowledge is not null, needsSteps: true).ConfigureAwait(false) ?? new StepProposal("", [], "the reply was empty."));

        // After a reply VERA can't use, or an empty one, the question still waits for its answer.
        if (proposal.Problem is null && proposal is not { Steps.Count: 0, Text: "" })
        {
            _asked = knowledge is not null && proposal is { Steps.Count: 0, Sheet.Question: not null };
        }

        return proposal;
    }

    // Steps for a site that isn't open were written for a page the model never saw. When the browser clearly shows something else, VERA opens the site
    // instead of running them, and the next steps are written there. When the model's steps start by going there themselves, those stay (EndingAtSite), and the
    // tester is only told why. Only here, for the first steps: later a test may leave its site on purpose.
    // Steps that can't be used are replaced the same way: the model writes others once it sees the site.
    // A site read off a picture isn't clear enough: the model sees the page too, and writes the address itself when it is another site.
    private StepProposal SiteFirst(StepProposal proposal)
    {
        if (knowledge?.IsBrowser(app.Name) != true || (proposal.Steps.Count == 0 && proposal.Problem is null) || chat.App is not { } read)
        {
            return proposal;
        }

        var screen = new ScreenState(read.WindowTitle, read.Elements, default, []);
        proposal = EndingAtSite(proposal, PlaceNow.Of(screen, isBrowser: true));
        if (proposal.Sheet is not { } sheet || TestSite.Read(sheet.Site) is not { } site || PlaceNow.SurelyOtherThan(site, screen) is not { } other)
        {
            return proposal;
        }

        var note = $"{AppNames.Shown(app.Name)} shows {other}, so VERA opens {site.Host} first.";
        if (TestSite.OpenedBy(proposal.Steps.ElementAtOrDefault(0), proposal.Steps.ElementAtOrDefault(1)) is { } opened && site.IsAddressedBy(opened.Host))
        {
            return proposal with { Note = note };
        }

        if (proposal.Steps.OfType<TypeStep>().Any(t => site.IsAddressedBy(t.Text)))
        {
            return proposal;
        }

        _opensFirst = site;
        return proposal with
        {
            Steps = [new TypeStep(site.Host, "the address bar"), new PressStep("enter")],
            Problem = null,
            More = true,
            Sheet = sheet.WithoutChecks(),
            Note = note,
        };
    }

    // Steps that start by opening a site end there, and the model writes the rest once it sees the page: it often writes the whole test for a page it never
    // saw, and counts its checks wrong. Not when the site is already open. Clicking the address bar first adds nothing, as typing into it does that.
    private static StepProposal EndingAtSite(StepProposal proposal, PlaceNow now)
    {
        IReadOnlyList<StepCommand> steps = proposal.Steps is [ClickStep click, ..] && UiKnowledge.MeansAddressBar(click.Target) ? [.. proposal.Steps.Skip(1)] : proposal.Steps;
        if (TestSite.OpenedBy(steps.ElementAtOrDefault(0), steps.ElementAtOrDefault(1)) is not { } opened || opened.Match(now) == SiteMatch.Yes)
        {
            return proposal;
        }

        return steps.Count == 2
            ? proposal with { Steps = steps }
            : proposal with { Steps = [steps[0], steps[1]], More = true, Sheet = proposal.Sheet?.WithoutChecks() };
    }

    public async Task<TestResult> RunAsync(TestPlan plan, ITestScreen screen, bool askBeforeRisky, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(screen);
        _asked = false;

        // The tester just started the test, so VERA's window is in front: questions are asked there, and it comes back at the end.
        var vera = runner.FrontNow();
        var run = new Run(this, plan, screen, askBeforeRisky, vera);
        var result = await StepBatches.RunAsync(new StepProposal("", plan.Steps, More: plan.LookAgain), run, _rules, ct, plan.ProposedByVera ? app.Name : null).ConfigureAwait(false);
        await runner.BringBackAsync(vera).ConfigureAwait(false);

        // A batch that couldn't start isn't in the result, but its steps are part of the test.
        var steps = run.Batches.SelectMany(b => b.Steps.Select((step, i) => new TestStep(step, b.Result?.Steps.ElementAtOrDefault(i)) { Replaced = b.Replaced && i == b.Steps.Count - 1 })).ToList();
        for (var i = 0; i < steps.Count; i++)
        {
            steps[i] = steps[i] with { Result = steps[i].Result is { } done ? done with { Number = i + 1 } : null };
        }

        var stopped = result.StoppedByTester || ct.IsCancellationRequested;
        var last = result.Results.Count > 0 ? result.Results[^1] : null;
        var problem = stopped || result.Verdict == Verdict.Passed ? null
            : run.Error is { } error ? ModelErrors.Describe(error, model)
            : last?.StoppedBy is { } stoppedBy ? ModelErrors.Describe(stoppedBy, model)
            : result.Problem ?? last?.Steps.LastOrDefault(s => s.Outcome != StepOutcome.Done)?.Message;
        var verdict = stopped ? Verdict.Inconclusive : result.Verdict;

        // Kept with the test like its steps, so a secret typed into the app is hidden in it too.
        var sheet = run.Sheet?.Masked(runner.Mask);
        if (verdict == Verdict.Passed && Unchecked(sheet, steps) is { Count: > 0 } open)
        {
            (verdict, problem) = (Verdict.Inconclusive, $"VERA didn't check: {string.Join("; ", open.Select(c => c.TrimEnd('.')))}.");
        }

        return new TestResult(verdict, stopped, steps, problem) { Sheet = sheet, Unfinished = run.Batches is [.., { More: true }] };
    }

    // A test with a condition nothing checked never passes.
    private static IReadOnlyList<string> Unchecked(TaskSheet? sheet, IReadOnlyList<TestStep> steps) =>
        sheet is null ? []
            : [.. sheet.After(steps.Select(s => (s.Step.ToString()!, s.Result?.Outcome))).Where(c => c.State == ConditionState.NotChecked).Select(c => c.Text)];

    // The kind's name comes from VERA's own files: the window's title only picks the file.
    private string WhereToType(UiKnowledge known)
    {
        var kind = known.AppOf(app.Name, chat.App?.WindowTitle ?? app.WindowTitle);
        return kind.Writes is null
            ? "When the tester doesn't say where to type and several places are possible, ask."
                + (known.IsBrowser(app.Name) ? " Never ask how to get to a site or where to type its address: it always goes into the address bar." : "")
            : $"This is {FindAdvice.WithArticle(kind.Name)}. When the tester doesn't say where to type, write: type \"…\" into {UiKnowledge.MainWritingArea}";
    }

    private async Task ReadAppAsync(CancellationToken ct)
    {
        var context = await reader.ReadAsync(app.ProcessId, app.Name, app.WindowTitle, ct, app.Window).ConfigureAwait(false);
        if (context.Problem is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        chat.SetApp(context);
    }

    // What the batches need, told to the screen with the steps numbered through the whole test.
    private sealed class Run(TestSession session, TestPlan plan, ITestScreen screen, bool askBeforeRisky, FrontWindow? vera) : IBatchHost
    {
        private int _before;
        private int? _changedNothing;

        // For the first step of the batch that does the rest another way.
        private string? _detour;

        /// <summary>Replaced: the batch ended at its last step here, which couldn't be done, and the next batch does the rest another way.</summary>
        public List<(IReadOnlyList<StepCommand> Steps, StepRunResult? Result, bool More, bool Replaced)> Batches { get; } = [];

        public Exception? Error { get; private set; }

        public TaskSheet? Sheet { get; private set; } = plan.Sheet;

        public async Task<StepRunResult?> RunAsync(StepProposal batch, CancellationToken ct)
        {
            StepRunResult? result = null;
            var detour = _detour;
            _detour = null;
            try
            {
                result = await session.RunStepsAsync(
                    batch.Steps, askBeforeRisky ? what => screen.AskAsync($"VERA is about to {what}. Go ahead?", ct) : null,
                    new Told<StepResult>(s => screen.Finished(Said(s) with { Number = _before + s.Number })),
                    new Told<StepActivity>(a => screen.Activity(a with { Number = _before + a.Number })),
                    Batches.Count > 0 || plan.ProposedByVera, vera, batch.More, plan.Sheet?.Goal, _before, _changedNothing, TestSite.Read(Sheet?.Site), ct).ConfigureAwait(false);
                result = result with { Steps = [.. result.Steps.Select(Said)] };
                _changedNothing = result.ChangedNothing;
            }
#pragma warning disable CA1031 // A run that can't start (e.g. the app closed) is the test's result, not a crash.
            catch (Exception e)
#pragma warning restore CA1031
            {
                Error = e;
            }

            Batches.Add((batch.Steps, result, batch.More, Replaced: false));
            _before += batch.Steps.Count;
            return result;

            StepResult Said(StepResult step) => detour is null || step is not { Number: 1, Outcome: StepOutcome.Done } ? step
                : step with { Detour = step.Detour is null ? detour : $"{detour} {step.Detour}" };
        }

        public async Task<bool> ReadAppAsync(CancellationToken ct)
        {
            screen.LookingAgain();
            return await TryAsync(async () =>
            {
                await session.ReadAppAsync(ct).ConfigureAwait(false);
                return true;
            }).ConfigureAwait(false);
        }

        public async Task<StepProposal?> AskNextAsync(CancellationToken ct)
        {
            var open = StillToCheck(Batches.SelectMany(b => b.Steps));
            var instead = InsteadOfItsSteps();
            var also = instead is null ? open : open is null ? instead : $"{instead}\n{open}";
            var next = await TryAsync(() => session._steps.AskNextAsync(ct, also, asksForSheet: open is not null)).ConfigureAwait(false);
            if (next is not null)
            {
                session._opensFirst = null;
            }

            if (next is { Problem: null, Sheet: { } later })
            {
                Sheet = Sheet?.With(later) ?? later;
            }

            return next;
        }

        public async Task<StepProposal?> AskOtherWayAsync(StepCommand failed, int number, CancellationToken ct)
        {
            // Whatever goes wrong here, the test ends with the step that couldn't be done.
            var error = Error;
            StepProposal? other = null;
            var ended = Batches[^1];
            IReadOnlyList<StepCommand> reached = [.. ended.Steps.Take(number)];
            if (await ReadAppAsync(ct).ConfigureAwait(false) && !ct.IsCancellationRequested)
            {
                var open = StillToCheck([.. Batches.SkipLast(1).SelectMany(b => b.Steps), .. reached]);
                other = await TryAsync(() => session._steps.AskOtherWayAsync(failed, AppNames.Shown(session.App.Name), ct, open, asksForSheet: open is not null)).ConfigureAwait(false);
            }

            // The same step again is no other way. Without a check the test would pass whatever the app did, where the steps that won't run would have looked.
            Error = error;
            if (other is not { Problem: null, Steps.Count: > 0 } || ct.IsCancellationRequested || other.Steps[0].Equals(failed)
                || (!other.More && !other.ChecksSomething && (ended.More || ended.Steps.Skip(number).Any(StepProposal.IsCheck))))
            {
                return null;
            }

            if (other.Sheet is { } later)
            {
                Sheet = Sheet?.With(later) ?? later;
            }

            Batches[^1] = ended with { Steps = reached, More = false, Replaced = true };
            _before -= ended.Steps.Count - number;
            _detour = $"Step {_before} couldn't be done, so VERA tried another way.";
            screen.AnotherWay(_before);
            return other;
        }

        public void ShowNext(StepProposal batch) => screen.MoreSteps(batch.Steps);

        public async Task<bool> ApproveAsync(StepProposal batch, IReadOnlyList<int> look, CancellationToken ct)
        {
            await session.BringBackAsync(vera).ConfigureAwait(false);
            return await screen.AskAsync($"VERA's next steps may send or change something: {string.Join(", ", look.Select(n => batch.Steps[n - 1]))}. Go ahead?", ct).ConfigureAwait(false);
        }

        // The model remembers its own steps, and the run it is told about hides what was typed: without this it would go on after steps that never ran,
        // or type the address again. Not when the tester took the address out.
        private string? InsteadOfItsSteps() =>
            session._opensFirst is { } site && Batches.SelectMany(b => b.Steps).OfType<TypeStep>().Any(t => site.IsAddressedBy(t.Text))
                ? $"VERA typed {site.Host} into the address bar instead of the steps you wrote: none of them ran. Write the steps of the test for the page that is open now, without going to the address again."
                : null;

        // The conditions none of these steps checks, as a JSON list: a condition can have any punctuation in it.
        private string? StillToCheck(IEnumerable<StepCommand> steps) =>
            Sheet?.Unchecked([.. steps.Select(s => s.ToString()!)]) is { Count: > 0 } open
                ? $"Still to check: {JsonSerializer.Serialize(open, TextsJson)}. Write the <task> block again with these passesWhen texts and the numbers of the steps that check them."
                : null;

        private async Task<T?> TryAsync<T>(Func<Task<T>> work)
        {
            try
            {
                return await work().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Reading the app and asking the model can fail in many ways; the test then ends with the reason.
            catch (Exception e)
#pragma warning restore CA1031
            {
                Error = e;
                return default;
            }
        }
    }

    private async Task<StepRunResult> RunStepsAsync(
        IReadOnlyList<StepCommand> steps, Func<string, Task<bool>>? approve, IProgress<StepResult> finished, IProgress<StepActivity> activity, bool proposed, FrontWindow? vera, bool more,
        string? goal, int stepsBefore, int? changedNothing, TestSite? site, CancellationToken ct)
    {
        var result = await runner.RunAsync(
            app.ProcessId, app.WindowTitle, steps, approve, finished, activity, ct, window: app.Window, proposedByVera: proposed, appName: app.Name, askIn: vera, leaveAppInFrontIfDone: more, goal: goal, parts: true, stepsBefore: stepsBefore, changedNothing: changedNothing, site: site).ConfigureAwait(false);
        chat.AddRun(steps, result);
        return result;
    }

    private Task BringBackAsync(FrontWindow? window) => runner.BringBackAsync(window);

    // Progress<T> would hand it to another thread, out of order.
    private sealed class Told<T>(Action<T> tell) : IProgress<T>
    {
        public void Report(T value) => tell(value);
    }
}
