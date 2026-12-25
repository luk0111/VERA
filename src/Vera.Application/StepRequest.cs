using System.Text;

namespace Vera.Application;

/// <summary>Asks the chat model for steps, and once more when it wrote some VERA can't use. The terminal and the window both ask this way.</summary>
/// <param name="session">The conversation the question goes into.</param>
/// <param name="apiKeyNames">Saved secrets that are VERA's own keys (<see cref="StepProposal.Read"/>).</param>
/// <param name="rules">What steps may never do; <see cref="RiskRules.Default"/> when null.</param>
/// <param name="send">Sends a message and gives the whole reply, or null when it was stopped or failed. Null reads the reply without showing it.</param>
/// <param name="onReply">Called with the first reply, before its steps are read.</param>
/// <param name="onProblem">Called with what is wrong, before the model is asked to correct it.</param>
public sealed class StepRequest(
    ChatSession session, IReadOnlyCollection<string> apiKeyNames, RiskRules? rules = null,
    Func<string, CancellationToken, Task<string?>>? send = null, Func<string, Task>? onReply = null, Action<string>? onProblem = null)
{
    private const string OnlyWords = "there were none between <steps> and </steps>, only words.";

    /// <summary>Null when the reply was stopped or failed.</summary>
    /// <param name="message">What the model is sent.</param>
    /// <param name="ct">The tester's stop.</param>
    /// <param name="asksForSheet">The message asks for a <see cref="TaskSheet"/>, so steps written again are asked for with it.</param>
    /// <param name="needsSteps">The message is a test to write, so an answer in words is asked for again as steps, unless it is a question or a refusal.</param>
    public Task<StepProposal?> AskAsync(string message, CancellationToken ct, bool asksForSheet = false, bool needsSteps = false) =>
        AskAsync(message, asksForSheet, needsSteps ? OnlyAnswers : _ => false, ct);

    private async Task<StepProposal?> AskAsync(string message, bool asksForSheet, Func<StepProposal, bool> lacksSteps, CancellationToken ct)
    {
        if (await SendAsync(message, ct) is not { } reply)
        {
            return null;
        }

        if (onReply is not null)
        {
            await onReply(reply);
        }

        var proposal = StepProposal.Read(reply, apiKeyNames, rules);
        var onlyWords = lacksSteps(proposal);
        if ((onlyWords ? OnlyWords : proposal.Problem) is not { } problem)
        {
            return proposal;
        }

        // JSON in the conversation makes the next JSON more likely, and steps in words more steps in words.
        if (onlyWords || StepProposal.IsActionJson(reply))
        {
            session.ForgetLastReply();
        }

        // Once: without hearing why, the model writes the same steps again.
        onProblem?.Invoke(problem);
        reply = await SendAsync(ChatSession.StepsRefusedNote(problem, asksForSheet), ct);
        if (reply is null)
        {
            return null;
        }

        proposal = StepProposal.Read(reply, apiKeyNames, rules);
        if (!onlyWords || !proposal.IsInWords)
        {
            return proposal;
        }

        // The tester would read a plan that never runs, and the model would write it again for every new try.
        session.ForgetLastReply();
        return proposal with { Problem = OnlyWords };
    }

    private static bool OnlyAnswers(StepProposal proposal) =>
        proposal is { Problem: null, Steps.Count: 0, Text.Length: > 0, Sheet: not { Question: not null } } && !ChatSession.IsRefusal(proposal.Text);

    /// <summary>Asks for the next steps after a batch that ended with <see cref="StepProposal.LookAgain"/>.</summary>
    /// <param name="ct">The tester's stop.</param>
    /// <param name="alsoSay">What else the model is told, on a line of its own; null adds nothing.</param>
    /// <param name="asksForSheet"><paramref name="alsoSay"/> asks for a <see cref="TaskSheet"/> (<see cref="AskAsync"/>).</param>
    public Task<StepProposal?> AskNextAsync(CancellationToken ct, string? alsoSay = null, bool asksForSheet = false) =>
        AskAsync(alsoSay is null ? ChatSession.NextBatchRequest : $"{ChatSession.NextBatchRequest}\n{alsoSay}", asksForSheet, p => p.IsInWords, ct);

    /// <summary>Asks for the rest of the test another way, after a step that couldn't be done. A proposal without steps says that there is none.</summary>
    /// <param name="failed">The step.</param>
    /// <param name="app">The program the test is about.</param>
    /// <param name="ct">The tester's stop.</param>
    /// <param name="alsoSay">As for <see cref="AskNextAsync"/>.</param>
    /// <param name="asksForSheet">As for <see cref="AskNextAsync"/>.</param>
    public Task<StepProposal?> AskOtherWayAsync(StepCommand failed, string app, CancellationToken ct, string? alsoSay = null, bool asksForSheet = false) =>
        AskAsync(alsoSay is null ? ChatSession.OtherWayRequest(failed, app) : $"{ChatSession.OtherWayRequest(failed, app)}\n{alsoSay}", asksForSheet, p => p.IsInWords, ct);

    private async Task<string?> SendAsync(string message, CancellationToken ct)
    {
        if (send is not null)
        {
            return await send(message, ct);
        }

        var reply = new StringBuilder();
        await foreach (var chunk in session.StreamReplyAsync(message, ct))
        {
            reply.Append(chunk);
        }

        return reply.ToString();
    }
}
