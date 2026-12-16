using System.Net;

using Vera.Llm;

namespace Vera.Application;

/// <summary>An error from asking the model or the app, in the tester's words (Ollama not running, model not installed, key or quota).</summary>
public static class ModelErrors
{
    /// <param name="model">The model that was asked; null when none is picked.</param>
    public static string Describe(Exception error, ConfiguredModel? model)
    {
        ArgumentNullException.ThrowIfNull(error);

        // The only models without a key run on this computer, in Ollama.
        var local = model is { NeedsApiKey: false };
        return error switch
        {
            LlmUnauthorizedException => error.Message,
            LlmDailyQuotaException => $"{error.Message} Switch to a local model in Settings to keep working.",

            // Ollama answers 404 when the model is not installed.
            HttpRequestException { StatusCode: HttpStatusCode.NotFound } when local => $"Model '{model!.Model}' is not installed. Run: ollama pull {model.Model}",
            HttpRequestException or IOException or OperationCanceledException => local
                ? "Could not reach Ollama. Start it and try again."
                : $"Could not reach {model?.DisplayName ?? "the model"}. Check your connection and try again.",
            _ => error.Message,
        };
    }
}
