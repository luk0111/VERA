using Microsoft.Extensions.DependencyInjection;

using Vera.Core;

namespace Vera.Secrets;

public static class SecretsServiceCollectionExtensions
{
    /// <summary>Registers one <see cref="WindowsCredentialSecretStore"/> as both the <see cref="ISecretStore"/> and the <see cref="IApiKeyStore"/>.</summary>
    public static IServiceCollection AddVeraSecrets(this IServiceCollection services)
    {
        services.AddSingleton<WindowsCredentialSecretStore>();
        services.AddSingleton<ISecretStore>(sp => sp.GetRequiredService<WindowsCredentialSecretStore>());
        services.AddSingleton<IApiKeyStore>(sp => sp.GetRequiredService<WindowsCredentialSecretStore>());
        return services;
    }
}
