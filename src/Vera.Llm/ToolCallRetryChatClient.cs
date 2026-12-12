using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;

namespace Vera.Llm;

/// <summary>
/// VERA gives Gemini no tools, yet a request such as "type gmail.com and screenshot the page" sometimes makes it try to call one.
/// Gemini then either ends with the finish reason <c>function_call_filter: MALFORMED_FUNCTION_CALL</c>, which the OpenAI SDK throws on,
/// or sends only the call and no text. Either way the question is asked once more; a second miss is an <see cref="UnreadableAnswerException"/>.
/// </summary>
internal sealed class ToolCallRetryChatClient(IChatClient inner) : DelegatingChatClient(inner)
{
    internal const string GaveNoAnswer =
        "The AI tried to use a tool VERA doesn't give it, so it gave no answer. Say it in other words, e.g. as the steps to test.";

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            var sawText = false;
            var missed = false;
            var updates = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
            await using (updates.ConfigureAwait(false))
            {
                while (true)
                {
                    try
                    {
                        if (!await updates.MoveNextAsync().ConfigureAwait(false))
                        {
                            missed = !sawText;
                            break;
                        }
                    }
                    catch (ArgumentOutOfRangeException e) when (IsMalformedCall(e))
                    {
                        // The finish reason comes last: text that already arrived is the answer.
                        missed = !sawText;
                        break;
                    }

                    var update = updates.Current;
                    if (update.Contents.Any(c => c is FunctionCallContent))
                    {
                        missed = !sawText;
                        break;
                    }

                    sawText |= !string.IsNullOrWhiteSpace(update.Text);
                    yield return update;
                }
            }

            if (!missed)
            {
                yield break;
            }

            if (attempt == 1)
            {
                throw new UnreadableAnswerException(GaveNoAnswer);
            }
        }
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(response.Text) || !response.Messages.SelectMany(m => m.Contents).Any(c => c is FunctionCallContent))
                {
                    return response;
                }
            }
            catch (ArgumentOutOfRangeException e) when (IsMalformedCall(e))
            {
            }

            if (attempt == 1)
            {
                throw new UnreadableAnswerException(GaveNoAnswer);
            }
        }
    }

    private static bool IsMalformedCall(ArgumentOutOfRangeException e) =>
        e.Message.Contains("MALFORMED_FUNCTION_CALL", StringComparison.Ordinal)
        || (e.ActualValue as string)?.Contains("MALFORMED_FUNCTION_CALL", StringComparison.Ordinal) == true;
}
