using System.Runtime.CompilerServices;

using Microsoft.Extensions.AI;

namespace Vera.Llm.Tests;

/// <summary>
/// Asked to "type gmail.com and screenshot the page", Gemini sometimes tries to call a tool VERA never gave it:
/// the OpenAI SDK then throws on Gemini's finish reason "function_call_filter: MALFORMED_FUNCTION_CALL", or the reply holds only a call and no text.
/// </summary>
public sealed class ToolCallRetryChatClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Exception Malformed = new ArgumentOutOfRangeException(
        "value", "function_call_filter: MALFORMED_FUNCTION_CALL", "Unknown ChatFinishReason value.");

    [Fact]
    public async Task A_malformed_call_is_asked_again_once()
    {
        var inner = new Scripted([Fail(Malformed)], [Text("Here are the steps.")]);

        var text = await StreamAsync(new ToolCallRetryChatClient(inner));

        text.ShouldBe("Here are the steps.");
        inner.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task A_reply_with_only_a_tool_call_is_asked_again_once()
    {
        var inner = new Scripted([Call()], [Text("Here are the steps.")]);

        var text = await StreamAsync(new ToolCallRetryChatClient(inner));

        text.ShouldBe("Here are the steps.");
    }

    [Fact]
    public async Task Failing_twice_says_what_happened_in_plain_words()
    {
        var inner = new Scripted([Fail(Malformed)], [Call()]);

        var error = await Should.ThrowAsync<UnreadableAnswerException>(() => StreamAsync(new ToolCallRetryChatClient(inner)));

        error.Message.ShouldContain("Say it in other words");
    }

    // The finish reason comes last: the text that already arrived is the answer.
    [Fact]
    public async Task A_malformed_call_after_text_keeps_the_text()
    {
        var inner = new Scripted([Text("Here are "), Text("the steps."), Fail(Malformed)]);

        var text = await StreamAsync(new ToolCallRetryChatClient(inner));

        text.ShouldBe("Here are the steps.");
        inner.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Other_errors_are_not_retried()
    {
        var inner = new Scripted([Fail(new HttpRequestException("down"))], [Text("never")]);

        await Should.ThrowAsync<HttpRequestException>(() => StreamAsync(new ToolCallRetryChatClient(inner)));
        inner.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task A_whole_answer_is_asked_again_once_too()
    {
        var inner = new Scripted([Fail(Malformed)], [Text("{\"action\":\"Click\"}")]);

        var response = await new ToolCallRetryChatClient(inner).GetResponseAsync([new ChatMessage(ChatRole.User, "hi")], null, Ct);

        response.Text.ShouldBe("{\"action\":\"Click\"}");
    }

    private static async Task<string> StreamAsync(ToolCallRetryChatClient client)
    {
        var text = "";
        await foreach (var update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")], null, Ct))
        {
            text += update.Text;
        }

        return text;
    }

    private static Func<ChatResponseUpdate> Text(string text) => () => new ChatResponseUpdate(ChatRole.Assistant, text);

    private static Func<ChatResponseUpdate> Call() =>
        () => new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("c1", "screenshot")]);

    private static Func<ChatResponseUpdate> Fail(Exception e) => () => throw e;

    private sealed class Scripted(params Func<ChatResponseUpdate>[][] replies) : IChatClient
    {
        public int Calls { get; private set; }

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var updates = new List<ChatResponseUpdate>();
            await foreach (var u in GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                updates.Add(u);
            }

            return updates.ToChatResponse();
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var reply = replies[Calls++];
            foreach (var next in reply)
            {
                await Task.Yield();
                yield return next();
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
