using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.AI;

namespace Vera.Llm.Tests;

public sealed class OllamaChatClientFactoryTests
{
    // One line of Ollama's chat answer: read the same whether the client streams or not.
    private const string Answer = """{"model":"qwen3-vl:8b","created_at":"2026-12-11T10:00:00Z","message":{"role":"assistant","content":"ok"},"done":true}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("http://server/ollama", "http://server/ollama/api/chat")]
    [InlineData("http://server/ollama/", "http://server/ollama/api/chat")]
    [InlineData("http://localhost:11434", "http://localhost:11434/api/chat")]
    [InlineData("http://localhost:11434/", "http://localhost:11434/api/chat")]
    public async Task Chat_requests_go_under_the_endpoint(string endpoint, string expected)
    {
        Uri? asked = null;
        using var handler = new FakeHandler((request, _) =>
        {
            asked = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Answer + "\n", Encoding.UTF8, "application/json"),
            });
        });
        using var client = OllamaChatClientFactory.Create(Profile(endpoint), handler);

        await client.GetResponseAsync("hi", cancellationToken: Ct);

        asked.ShouldBe(new Uri(expected));
    }

    // Only a careful question is worth the wait.
    [Theory]
    [InlineData(null, false, false)]
    [InlineData(ReasoningEffort.None, false, false)]
    [InlineData(ReasoningEffort.Low, true, true)]
    [InlineData(ReasoningEffort.Medium, false, true)]
    [InlineData(ReasoningEffort.High, false, true)]
    public async Task A_careful_question_makes_the_model_think(ReasoningEffort? effort, bool profileThinks, bool expected)
    {
        var sent = new List<bool>();
        using var client = Asked(sent, _ => HttpStatusCode.OK, profileThinks);

        await client.GetResponseAsync("hi", Thinks(effort), Ct);

        sent.ShouldBe([expected]);
    }

    // Ollama answers 400 when a model can't think. The question is still answered, and later ones don't try again.
    [Fact]
    public async Task A_model_that_cant_think_is_asked_once_more_without()
    {
        var sent = new List<bool>();
        using var client = Asked(sent, think => think ? HttpStatusCode.BadRequest : HttpStatusCode.OK);

        (await client.GetResponseAsync("hi", Thinks(ReasoningEffort.Medium), Ct)).Text.ShouldBe("ok");
        await client.GetResponseAsync("hi", Thinks(ReasoningEffort.Medium), Ct);

        sent.ShouldBe([true, false, false]);
    }

    // Something else is wrong with the question: that says nothing about thinking.
    [Fact]
    public async Task A_question_that_fails_either_way_doesnt_turn_thinking_off()
    {
        var sent = new List<bool>();
        var works = false;
        using var client = Asked(sent, _ => works ? HttpStatusCode.OK : HttpStatusCode.BadRequest);

        await Should.ThrowAsync<Exception>(() => client.GetResponseAsync("hi", Thinks(ReasoningEffort.Medium), Ct));
        works = true;
        await client.GetResponseAsync("hi", Thinks(ReasoningEffort.Medium), Ct);

        sent.ShouldBe([true, false, true]);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Another_error_isnt_asked_again(HttpStatusCode error)
    {
        var sent = new List<bool>();
        using var client = Asked(sent, _ => error);

        await Should.ThrowAsync<Exception>(() => client.GetResponseAsync("hi", Thinks(ReasoningEffort.Medium), Ct));

        sent.ShouldBe([true]);
    }

    private static ChatOptions Thinks(ReasoningEffort? effort) => new() { Reasoning = effort is { } e ? new ReasoningOptions { Effort = e } : null };

    // Notes "think" of each request.
    private static IChatClient Asked(List<bool> sent, Func<bool, HttpStatusCode> answers, bool profileThinks = false)
    {
#pragma warning disable CA2000 // The client owns it.
        var handler = new FakeHandler(async (request, ct) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            sent.Add(body.RootElement.GetProperty("think").GetBoolean());
            var status = answers(sent[^1]);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(status == HttpStatusCode.OK ? Answer + "\n" : """{"error":"\"qwen3-vl:8b\" does not support thinking"}""", Encoding.UTF8, "application/json"),
            };
        });
#pragma warning restore CA2000
        return OllamaChatClientFactory.Create(Profile("http://localhost:11434", profileThinks), handler);
    }

    private static LlmProfile Profile(string endpoint, bool think = false) => new()
    {
        Think = think,
        Name = "local",
        Provider = "Ollama",
        Endpoint = endpoint,
        Model = "qwen3-vl:8b",
    };
}
