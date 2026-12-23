using Microsoft.Extensions.AI;

using OllamaSharp;
using OllamaSharp.Models;
using OllamaSharp.Models.Exceptions;

namespace Vera.Llm;

/// <summary>
/// Has a local model think about a question that asks for it with <see cref="ReasoningEffort.Medium"/> or more, which Ollama doesn't read. Any other question goes as the profile says.
/// A model that can't think refuses such a question with a 400. Then it is asked once more without thinking, and so is every later one.
/// </summary>
internal sealed class OllamaThinkingChatClient(IChatClient inner, bool always) : DelegatingChatClient(inner)
{
    private volatile bool _cant;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var think = always || options?.Reasoning?.Effort >= ReasoningEffort.Medium;
        if (think && !_cant)
        {
            try
            {
                return await base.GetResponseAsync(messages, With(options, think: true), cancellationToken).ConfigureAwait(false);
            }
            catch (OllamaException)
            {
                // Only a 400 comes as this. Thinking or something else in the question: asking without it tells.
            }
        }

        var response = await base.GetResponseAsync(messages, With(options, think: false), cancellationToken).ConfigureAwait(false);
        _cant |= think;
        return response;
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, With(options, always), cancellationToken);

    private static ChatOptions With(ChatOptions? options, bool think) => (options?.Clone() ?? new ChatOptions()).AddOllamaOption(OllamaOption.Think, think);
}
