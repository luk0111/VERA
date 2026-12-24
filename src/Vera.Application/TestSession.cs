using Vera.Core;
using Vera.Llm;

namespace Vera.Application;

/// <summary>The steps of a test the tester is about to run.</summary>
/// <param name="LookAgain">After these steps VERA looks at the app and writes the next ones (<see cref="StepProposal.More"/>).</param>
/// <param name="ProposedByVera">The AI wrote them and the tester didn't change them, so <see cref="RiskRules.NeverDo"/> applies.</param>
public sealed record TestPlan(IReadOnlyList<StepCommand> Steps, bool LookAgain, bool ProposedByVera);

/// <param name="Result">Null when the step wasn't reached or didn't finish.</param>
public sealed record TestStep(StepCommand Step, StepResult? Result);

/// <summary>How a whole test went, also one that ran in several batches.</summary>
/// <param name="Problem">In the tester's words: what the check that failed saw, or why VERA couldn't go on. Null when the test passed or the tester stopped it.</param>
public sealed record TestResult(Verdict Verdict, bool StoppedByTester, IReadOnlyList<TestStep> Steps, string? Problem);

/// <summary>What a screen hears while a test runs. Called from the runner's thread. Steps are numbered from 1 through the whole test.</summary>
public interface ITestScreen
{
    void Activity(StepActivity activity);

    void Finished(StepResult result);

    /// <summary>VERA looks at the app again and writes the next steps.</summary>
    void LookingAgain();

    void MoreSteps(IReadOnlyList<StepCommand> steps);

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
public sealed class TestSession(
    ChatSession chat, ChatAppContextReader reader, StepRunner runner, RunningAppInfo app, ConfiguredModel model, IReadOnlyCollection<string> apiKeyNames, RiskRules? rules = null)
    : ITestSession
{
    private readonly RiskRules _rules = rules ?? RiskRules.Default;
    private readonly StepRequest _steps = new(chat, apiKeyNames, rules);
    private volatile bool _isWriting;

    public RunningAppInfo App => app;

    public string? Waiting => runner.Busy?.Now;

    public bool IsWriting => _isWriting;

    public async Task<StepProposal> WriteStepsAsync(string what, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        await ReadAppAsync(ct).ConfigureAwait(false);
        _isWriting = true;
        try
        {
            // In a window everything the tester writes is a test; the chat would also take it as a question.
            return await _steps.AskAsync($"Write the steps to test this in the app, with a check at the end: {what.Trim()}", ct).ConfigureAwait(false)
                ?? new StepProposal("", [], "the reply was empty.");
        }
        finally
        {
            _isWriting = false;
        }
    }

    public async Task<TestResult> RunAsync(TestPlan plan, ITestScreen screen, bool askBeforeRisky, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(screen);

        // The tester just started the test, so VERA's window is in front: questions are asked there, and it comes back at the end.
        var vera = runner.FrontNow();
        var run = new Run(this, plan, screen, askBeforeRisky, vera);
        var result = await StepBatches.RunAsync(new StepProposal("", plan.Steps, More: plan.LookAgain), run, _rules, ct).ConfigureAwait(false);
        await runner.BringBackAsync(vera).ConfigureAwait(false);

        // A batch that couldn't start isn't in the result, but its steps are part of the test.
        var steps = run.Batches.SelectMany(b => b.Steps.Select((step, i) => new TestStep(step, b.Result?.Steps.ElementAtOrDefault(i)))).ToList();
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
        return new TestResult(stopped ? Verdict.Inconclusive : result.Verdict, stopped, steps, problem);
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

        public List<(IReadOnlyList<StepCommand> Steps, StepRunResult? Result)> Batches { get; } = [];

        public Exception? Error { get; private set; }

        public async Task<StepRunResult?> RunAsync(StepProposal batch, CancellationToken ct)
        {
            StepRunResult? result = null;
            try
            {
                result = await session.RunStepsAsync(
                    batch.Steps, askBeforeRisky ? what => screen.AskAsync($"VERA is about to {what}. Go ahead?", ct) : null,
                    new Told<StepResult>(s => screen.Finished(s with { Number = _before + s.Number })),
                    new Told<StepActivity>(a => screen.Activity(a with { Number = _before + a.Number })),
                    Batches.Count > 0 || plan.ProposedByVera, vera, batch.More, ct).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // A run that can't start (e.g. the app closed) is the test's result, not a crash.
            catch (Exception e)
#pragma warning restore CA1031
            {
                Error = e;
            }

            Batches.Add((batch.Steps, result));
            _before += batch.Steps.Count;
            return result;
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

        public Task<StepProposal?> AskNextAsync(CancellationToken ct) => TryAsync(() => session._steps.AskNextAsync(ct));

        public void ShowNext(StepProposal batch) => screen.MoreSteps(batch.Steps);

        public async Task<bool> ApproveAsync(StepProposal batch, IReadOnlyList<int> look, CancellationToken ct)
        {
            await session.BringBackAsync(vera).ConfigureAwait(false);
            return await screen.AskAsync($"VERA's next steps may send or change something: {string.Join(", ", look.Select(n => batch.Steps[n - 1]))}. Go ahead?", ct).ConfigureAwait(false);
        }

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
        CancellationToken ct)
    {
        var result = await runner.RunAsync(
            app.ProcessId, app.WindowTitle, steps, approve, finished, activity, ct, window: app.Window, proposedByVera: proposed, appName: app.Name, askIn: vera, leaveAppInFrontIfDone: more).ConfigureAwait(false);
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
