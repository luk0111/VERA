using System.ClientModel;

using Microsoft.Extensions.AI;

using OpenAI.Chat;

namespace Vera.Llm;

/// <summary>
/// Sends <see cref="ReasoningEffort.None"/> as Gemini's fastest level, <c>minimal</c>: Gemini 3 can't turn thinking off, and <see cref="ReasoningEffort"/> has no such level.
/// Some Gemini models refuse it with a 400. Then the question is asked once more with <c>low</c>, and so is every later one.
/// </summary>
internal sealed class MinimalThinkingChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    private volatile bool _refused;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<Microsoft.Extensions.AI.ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (options?.Reasoning?.Effort != ReasoningEffort.None)
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        if (!_refused)
        {
            try
            {
                return await base.GetResponseAsync(messages, Minimal(options), cancellationToken).ConfigureAwait(false);
            }
            catch (ClientResultException e) when (e.Status == 400)
            {
                // The level or something else in the question: asking with "low" tells.
            }
        }

        var low = options.Clone();
        low.Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low };
        var response = await base.GetResponseAsync(messages, low, cancellationToken).ConfigureAwait(false);
        _refused = true;
        return response;
    }

    private static ChatOptions Minimal(ChatOptions options)
    {
        var minimal = options.Clone();
        minimal.Reasoning = null;
#pragma warning disable OPENAI001 // The level is marked as experimental in the SDK.
        minimal.RawRepresentationFactory = _ => new ChatCompletionOptions { ReasoningEffortLevel = new ChatReasoningEffortLevel("minimal") };
#pragma warning restore OPENAI001
        return minimal;
    }
}
