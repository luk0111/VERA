using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using Vera.Core;
using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

public sealed class LlmServiceCollectionExtensionsTests
{
    private static readonly LlmProfile Local = new()
    {
        Name = "local",
        Provider = "Ollama",
        DisplayName = "Local",
        Endpoint = "http://localhost:11434",
        Model = "qwen3-vl:8b",
        ContextSize = 4096,
    };

    private static readonly LlmProfile Gemini = new()
    {
        Name = "gemini",
        Provider = "Gemini",
        DisplayName = "Gemini",
        Endpoint = "https://generativelanguage.googleapis.com",
        Model = "gemini-3.5-flash-lite",
        ApiKeyName = "gemini",
    };

    [Fact]
    public void Each_profile_is_registered_under_its_name()
    {
        using var provider = Build();

        provider.GetRequiredKeyedService<LlmProfile>("local").ShouldBe(Local);
        provider.GetRequiredKeyedService<LlmProfile>("gemini").ShouldBe(Gemini);
        provider.GetRequiredKeyedService<IChatClient>("gemini").ShouldNotBeSameAs(provider.GetRequiredKeyedService<IChatClient>("local"));
        provider.GetRequiredKeyedService<IConnectionChecker>("local").ShouldBeOfType<OllamaConnectionChecker>();
        provider.GetRequiredKeyedService<IConnectionChecker>("gemini").ShouldBeOfType<GeminiConnectionChecker>();
        provider.GetRequiredKeyedService<ILlmClient>("gemini").ShouldNotBeSameAs(provider.GetRequiredKeyedService<ILlmClient>("local"));
    }

    [Fact]
    public void The_default_profile_is_also_registered_without_a_name()
    {
        using var provider = Build();

        provider.GetRequiredService<LlmProfile>().ShouldBe(Local);
        provider.GetRequiredService<IChatClient>().ShouldBeSameAs(provider.GetRequiredKeyedService<IChatClient>("local"));
        provider.GetRequiredService<IConnectionChecker>().ShouldBeSameAs(provider.GetRequiredKeyedService<IConnectionChecker>("local"));
        provider.GetRequiredService<ILlmClient>().ShouldBeSameAs(provider.GetRequiredKeyedService<ILlmClient>("local"));
    }

    [Fact]
    public void A_Gemini_profile_without_an_ApiKeyName_is_rejected()
    {
        var error = Should.Throw<ArgumentException>(() => new ServiceCollection().AddVeraLlm(Gemini with { ApiKeyName = " " }));

        error.Message.ShouldStartWith("Provider 'Gemini' needs an 'ApiKeyName'");
    }

    [Fact]
    public void An_unknown_provider_is_not_supported()
    {
        var error = Should.Throw<NotSupportedException>(() => new ServiceCollection().AddVeraLlm(Local with { Provider = "Anthropic" }));

        error.Message.ShouldBe("Provider 'Anthropic' is not implemented yet.");
    }

    [Fact]
    public void A_hosted_model_gets_the_sensitive_check_when_it_is_on()
    {
        using var provider = Build(new SensitiveImageOptions { Enabled = true });

        provider.GetRequiredKeyedService<IImageGuard>("gemini").ShouldBeOfType<SensitiveImageGuard>();
    }

    [Fact]
    public void A_model_on_this_computer_never_gets_the_sensitive_check()
    {
        using var provider = Build(new SensitiveImageOptions { Enabled = true });

        provider.GetRequiredKeyedService<IImageGuard>("local").ShouldBeSameAs(NoImageGuard.Instance);
        provider.GetRequiredService<IImageGuard>().ShouldBeSameAs(NoImageGuard.Instance);
    }

    [Fact]
    public void The_sensitive_check_is_off_by_default()
    {
        using var provider = Build();

        provider.GetRequiredKeyedService<IImageGuard>("gemini").ShouldBeSameAs(NoImageGuard.Instance);
    }

    private static ServiceProvider Build(SensitiveImageOptions sensitiveImage) =>
        new ServiceCollection()
            .AddSingleton<IApiKeyStore>(new FakeSecretStore())
            .AddVeraLlm(Local, asDefault: true, sensitiveImage: sensitiveImage)
            .AddVeraLlm(Gemini, asDefault: false, sensitiveImage: sensitiveImage)
            .BuildServiceProvider();

    private static ServiceProvider Build() =>
        new ServiceCollection()
            .AddSingleton<IApiKeyStore>(new FakeSecretStore())
            .AddVeraLlm(Local, asDefault: true)
            .AddVeraLlm(Gemini, asDefault: false)
            .BuildServiceProvider();
}
