using Meziantou.Framework.Win32;

using Vera.Core;

namespace Vera.Secrets;

/// <summary>
/// Keeps secrets in Windows Credential Manager as generic credentials. The secret <c>gemini</c> is the credential <c>VERA/gemini</c>.
/// Values never leave this class except as the return value of <see cref="GetAsync"/>.
/// </summary>
public sealed class WindowsCredentialSecretStore : ISecretStore, IApiKeyStore
{
    private const string Prefix = "VERA/";

    /// <summary>The credential's target name in Credential Manager, e.g. <c>VERA/gemini</c>.</summary>
    internal static string TargetName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return Prefix + name.Trim();
    }

    public Task<string?> GetAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var value = CredentialManager.ReadCredential(TargetName(name))?.Password;
        return Task.FromResult(string.IsNullOrEmpty(value) ? null : value);
    }

    public Task SetAsync(string name, string value, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        ct.ThrowIfCancellationRequested();
        CredentialManager.WriteCredential(TargetName(name), userName: name.Trim(), secret: value, CredentialPersistence.LocalMachine);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        CredentialManager.TryDeleteCredential(TargetName(name));
        return Task.CompletedTask;
    }

    /// <summary>The names under <c>VERA/</c>, without the prefix. Model keys are among them until test secrets move to their own names.</summary>
    public Task<IReadOnlyList<string>> ListAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<string> names = [.. CredentialManager.EnumerateCredentials(Prefix + "*")
            .Select(c => c.ApplicationName)
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(n => n[Prefix.Length..])
            .Order(StringComparer.Ordinal)];
        return Task.FromResult(names);
    }
}
