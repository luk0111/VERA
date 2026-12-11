using System.Net;
using System.Text;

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

    private static LlmProfile Profile(string endpoint) => new()
    {
        Name = "local",
        Provider = "Ollama",
        Endpoint = endpoint,
        Model = "qwen3-vl:8b",
    };
}
