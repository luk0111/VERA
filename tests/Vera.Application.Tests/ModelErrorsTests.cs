using System.Net;
using System.Net.Sockets;

using Vera.Llm;

namespace Vera.Application.Tests;

public sealed class ModelErrorsTests
{
    private static readonly ConfiguredModel Local = new("local", "Ollama", "Local", "qwen3-vl:8b", false, "");
    private static readonly ConfiguredModel Gemini = new("gemini", "Gemini", "Gemini", "gemini-3.5-flash-lite", true, "gemini");

    [Fact]
    public void A_missing_local_model_says_how_to_get_it() =>
        ModelErrors.Describe(new HttpRequestException("404", null, HttpStatusCode.NotFound), Local)
            .ShouldBe("Model 'qwen3-vl:8b' is not installed. Run: ollama pull qwen3-vl:8b");

    [Fact]
    public void No_connection_names_the_model() =>
        ModelErrors.Describe(new HttpRequestException("no route"), Gemini).ShouldBe("Could not reach Gemini. Check your connection and try again.");

    [Fact]
    public void Ollama_that_isnt_running_is_said() =>
        ModelErrors.Describe(new IOException("refused", new SocketException()), Local).ShouldBe("Could not reach Ollama. Start it and try again.");

    [Fact]
    public void An_answer_that_breaks_off_is_a_connection_problem() =>
        ModelErrors.Describe(new HttpIOException(HttpRequestError.ResponseEnded), Gemini).ShouldBe("Could not reach Gemini. Check your connection and try again.");

    [Fact]
    public void A_file_that_cant_be_written_is_not_the_models_fault() =>
        ModelErrors.Describe(new IOException("The disk is full."), Local).ShouldBe("The disk is full.");

    [Fact]
    public void A_used_up_quota_offers_the_local_model() =>
        ModelErrors.Describe(new LlmDailyQuotaException("The free requests for today are used up."), Gemini)
            .ShouldBe("The free requests for today are used up. Switch to a local model in Settings to keep working.");

    [Fact]
    public void Anything_else_keeps_its_own_words() =>
        ModelErrors.Describe(new InvalidOperationException("The app is closed."), Gemini).ShouldBe("The app is closed.");
}
