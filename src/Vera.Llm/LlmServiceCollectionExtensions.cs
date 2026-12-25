using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using Vera.Core;
using Vera.Llm.Detection;
using Vera.Vision;
using Vera.Vision.Detection;
using Vera.Vision.Frames;

namespace Vera.Llm;

public static class LlmServiceCollectionExtensions
{
    /// <summary>The close-up size for <see cref="AddVeraLlm"/> when none is given, in pixels.</summary>
    public const int DefaultZoomBelow = 40;

    /// <summary>
    /// Registers the profile, its <see cref="IChatClient"/>, the <see cref="ILlmClient"/> on top of it (with the <see cref="ImagePipeline"/> and <see cref="IFrameSink"/> from the container, if any), its <see cref="IConnectionChecker"/>,
    /// and the <see cref="IElementDetector"/> and <see cref="IElementLocator"/> computer vision uses, keyed by <see cref="LlmProfile.Name"/>.
    /// With <paramref name="asDefault"/>, also registers them without a key.
    /// Supported providers: <c>Ollama</c> and <c>Gemini</c>. <c>Gemini</c> needs an <see cref="IApiKeyStore"/> in the container.
    /// </summary>
    /// <exception cref="NotSupportedException">The provider is not implemented.</exception>
    /// <exception cref="ArgumentException">The profile is missing a setting its provider needs.</exception>
    /// <param name="hideWords">
    /// Words the tester wants hidden from models that don't run on this computer, e.g. their name. Emails, numbers and codes are hidden anyway (see <see cref="PersonalData"/>).
    /// </param>
    /// <param name="zoomBelow">
    /// For the profile's <see cref="IElementLocator"/>: a box the model drew whose larger side is under this many pixels gets a close-up. The app reads it from <c>Vision:Locate:ZoomBelow</c>.
    /// </param>
    public static IServiceCollection AddVeraLlm(
        this IServiceCollection services, LlmProfile profile, bool asDefault = true, IReadOnlyCollection<string>? hideWords = null, int zoomBelow = DefaultZoomBelow)
    {
        ArgumentNullException.ThrowIfNull(profile);
        IReadOnlyCollection<string> words = hideWords ?? [];

        var key = profile.Name;
        if (IsProvider(profile, "Ollama"))
        {
            services.AddKeyedSingleton(key, (_, _) => ProtectIfHosted(OllamaChatClientFactory.Create(profile), profile, words));
            services.AddKeyedSingleton<IConnectionChecker>(key, (_, _) =>
                new OllamaConnectionChecker(new HttpClient { BaseAddress = BaseAddress(profile.Endpoint) }));
        }
        else if (IsProvider(profile, "Gemini"))
        {
            if (string.IsNullOrWhiteSpace(profile.ApiKeyName))
            {
                throw new ArgumentException("Provider 'Gemini' needs an 'ApiKeyName' (the name of the secret that holds the key, e.g. gemini).");
            }

            services.AddKeyedSingleton(key, (sp, _) => ProtectIfHosted(GeminiChatClientFactory.Create(profile, sp.GetRequiredService<IApiKeyStore>(), sp.GetService<ModelBusy>()), profile, words));
            services.AddKeyedSingleton<IConnectionChecker>(key, (sp, _) =>
                new GeminiConnectionChecker(new HttpClient { BaseAddress = BaseAddress(profile.Endpoint) }, sp.GetRequiredService<IApiKeyStore>()));
        }
        else
        {
            throw new NotSupportedException($"Provider '{profile.Provider}' is not implemented yet.");
        }

        services.AddKeyedSingleton(key, profile);
        services.AddKeyedSingleton<ILlmClient>(key, (sp, _) => new ChatLlmClient(
            sp.GetRequiredKeyedService<IChatClient>(key), profile.MaxElements, sp.GetService<ImagePipeline>(), sp.GetService<IFrameSink>(),
            profile.RunsOnThisComputer ? null : words, sp.GetService<ITextReader>(), sp.GetService<PrivacyChoice>(), sp.GetService<IPictureFinder>()));

        var boxFormat = IsProvider(profile, "Gemini") ? BoxFormat.YxGemini : BoxFormat.XyQwen;
        services.AddKeyedSingleton<IElementDetector>(key, (sp, _) => new ModelElementDetector(
            sp.GetRequiredKeyedService<IChatClient>(key), boxFormat, profile.MaxElements, sp.GetService<ImagePipeline>() ?? ImagePipeline.Default, sp.GetService<IFrameSink>() ?? NullFrameSink.Instance));
        services.AddKeyedSingleton<IElementLocator>(key, (sp, _) => new ModelElementLocator(
            sp.GetRequiredKeyedService<IChatClient>(key), boxFormat, sp.GetService<ImagePipeline>() ?? ImagePipeline.Default, sp.GetService<IFrameSink>() ?? NullFrameSink.Instance, zoomBelow));

        if (asDefault)
        {
            services.AddSingleton(profile);
            services.AddSingleton(sp => sp.GetRequiredKeyedService<IChatClient>(key));
            services.AddSingleton(sp => sp.GetRequiredKeyedService<IConnectionChecker>(key));
            services.AddSingleton(sp => sp.GetRequiredKeyedService<ILlmClient>(key));
        }

        return services;
    }

    // A model on another computer (Gemini, or Ollama on a server) gets the app's text only after personal data is hidden in it.
    private static IChatClient ProtectIfHosted(IChatClient client, LlmProfile profile, IReadOnlyCollection<string> hideWords) =>
        profile.RunsOnThisComputer ? client : new PersonalDataChatClient(client, hideWords);

    // The text reader comes from the system's adapter; without one the guard stops the call instead of sending an unchecked picture.

    private static bool IsProvider(LlmProfile profile, string provider) =>
        string.Equals(profile.Provider, provider, StringComparison.OrdinalIgnoreCase);

    // A trailing slash keeps any path in the endpoint when relative URIs like "api/tags" are resolved.
    internal static Uri BaseAddress(string endpoint) =>
        new(endpoint.EndsWith('/') ? endpoint : endpoint + "/");
}
