using Vera.Core;

namespace Vera.Application;

/// <summary>What <see cref="StepBatches"/> needs from the screen it runs under.</summary>
public interface IBatchHost
{
    /// <summary>Runs the steps and tells the model how they ended. Null when the run couldn't start; the host showed why.</summary>
    Task<StepRunResult?> RunAsync(StepProposal batch, CancellationToken ct);

    /// <summary>Reads the app's window again for the model. False when it couldn't; the host showed why.</summary>
    Task<bool> ReadAppAsync(CancellationToken ct);

    /// <summary>The model's next steps; null when the reply was stopped or failed.</summary>
    Task<StepProposal?> AskNextAsync(CancellationToken ct);

    /// <summary>Reads the app again and asks the model to write the rest of the test another way. From then on that batch ends at the step that couldn't be done.
    /// Null when the model knows no other way, or can't be asked: then everything stays as it was.</summary>
    /// <param name="failed">The step that couldn't be done (<see cref="StepResult.CouldTryAnotherWay"/>).</param>
    /// <param name="number">Its number in the batch that ran last, from 1.</param>
    Task<StepProposal?> AskOtherWayAsync(StepCommand failed, int number, CancellationToken ct);

    /// <summary>The next steps are known and can be shown.</summary>
    void ShowNext(StepProposal batch);

    /// <summary>Asks the tester before next steps that may send, change or type a secret: their first yes didn't cover those.</summary>
    /// <param name="look">The numbers of those steps, from 1.</param>
    Task<bool> ApproveAsync(StepProposal batch, IReadOnlyList<int> look, CancellationToken ct);
}

/// <param name="Steps">Every batch's steps, also those not reached in the last one, but without those another way took the place of.</param>
/// <param name="Results">One per batch that ran.</param>
/// <param name="More">The last batch wanted another look.</param>
/// <param name="Problem">Why the test ended early, when that isn't in the last result.</param>
public sealed record BatchesResult(
    Verdict Verdict, bool StoppedByTester, IReadOnlyList<StepCommand> Steps, IReadOnlyList<StepRunResult> Results, bool More, string? Problem)
{
    public IReadOnlyList<string> Folders => [.. Results.Select(r => r.Folder)];
}

/// <summary>
/// Runs steps that end with "look again" (#105): after each batch VERA reads the app and asks the model for the next one, until a batch without it,
/// a step not done, or <see cref="ChatSession.MaxBatches"/>. The tester approved once, so the batches run without asking, except for steps worth a look.
/// When a step of VERA's own can't be done because its element isn't there, the model gets one chance to write the rest another way.
/// </summary>
public static class StepBatches
{
    internal const string Stopped = "Stopped by you.";

    /// <param name="ct">The tester's stop, for the whole task.</param>
    /// <param name="proposedFor">The program VERA wrote the steps for, when the tester didn't change them: then a step whose element isn't there gets another way, once.
    /// Null for the tester's own steps, which are done as written or not at all.</param>
    public static async Task<BatchesResult> RunAsync(StepProposal first, IBatchHost host, RiskRules rules, CancellationToken ct, string? proposedFor = null)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(host);
        var steps = new List<StepCommand>();
        var results = new List<StepRunResult>();
        var batch = first;
        var more = first.More;
        var triedAnotherWay = false;

        BatchesResult End(Verdict verdict, string? problem = null, bool stopped = false) => new(verdict, stopped, steps, results, more, problem);

        for (var round = 1; ; round++)
        {
            // It couldn't start, e.g. the app was closed, so the task didn't pass.
            if (await host.RunAsync(batch, ct) is not { } result)
            {
                return End(Verdict.Inconclusive);
            }

            steps.AddRange(batch.Steps);
            results.Add(result);
            more = batch.More;
            if (!triedAnotherWay && round < ChatSession.MaxBatches && proposedFor is not null && result.Steps is [.., { CouldTryAnotherWay: true } failed]
                && !MayHaveChangedSomething([.. results.SelectMany(r => r.Steps).SkipLast(1)], proposedFor))
            {
                triedAnotherWay = true;
                var other = await host.AskOtherWayAsync(failed.Step, failed.Number, ct);
                if (ct.IsCancellationRequested)
                {
                    return End(Verdict.Inconclusive, Stopped, stopped: true);
                }

                if (other is not null)
                {
                    // Neither the step that couldn't be done nor those after it.
                    var left = batch.Steps.Count - (result.Steps.Count - 1);
                    steps.RemoveRange(steps.Count - left, left);
                    more = other.More;
                    if (!await ShowAsync(other))
                    {
                        return End(Verdict.Inconclusive, stopped: true);
                    }

                    batch = other;
                    continue;
                }
            }

            if (result.Verdict != Verdict.Passed || !batch.More)
            {
                return End(result.Verdict, stopped: result.StoppedByTester);
            }

            if (round == ChatSession.MaxBatches)
            {
                return End(Verdict.Inconclusive, $"VERA stopped after {ChatSession.MaxBatches} rounds of steps.");
            }

            // After a read that failed the next steps would be written for an old picture.
            var read = await host.ReadAppAsync(ct);
            if (!read && !ct.IsCancellationRequested)
            {
                return End(Verdict.Inconclusive);
            }

            var next = ct.IsCancellationRequested ? null : await host.AskNextAsync(ct);
            if (ct.IsCancellationRequested)
            {
                return End(Verdict.Inconclusive, Stopped, stopped: true);
            }

            if (next is null || next.Problem is not null || next.Steps.Count == 0)
            {
                return End(Verdict.Inconclusive, next?.Problem is { } problem ? $"VERA's next steps can't be used: {problem}" : "VERA wrote no next steps.");
            }

            if (!await ShowAsync(next))
            {
                return End(Verdict.Inconclusive, stopped: true);
            }

            batch = next;
        }

        // False when the tester doesn't want these steps to run.
        async Task<bool> ShowAsync(StepProposal next)
        {
            host.ShowNext(next);
            return next.ToLookAt(rules) is not { Count: > 0 } look || (await host.ApproveAsync(next, look, ct) && !ct.IsCancellationRequested);
        }

        // Another way could send or delete it twice. Also when only the element's name says so, and not the step.
        bool MayHaveChangedSomething(IReadOnlyList<StepResult> done, string app) => done
            .Where((ran, i) => (StepProposal.DeservesALook(ran.Step, rules) && !StepProposal.OnlyOpensASite(ran.Step, i == 0 ? null : done[i - 1].Step, app))
                || ran.Found?.Any(f => f.Element is { } element && rules.IsRisky(element.Name)) == true)
            .Any();
    }
}
