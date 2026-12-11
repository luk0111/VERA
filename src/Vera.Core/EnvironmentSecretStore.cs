namespace Vera.Core;

/// <summary>
/// Reads secrets from environment variables: the secret <c>gemini</c> is <c>VERA_GEMINI_API_KEY</c>.
/// Used where there is no Windows Credential Manager (macOS) and by integration tests. It is read-only.
/// </summary>
public sealed class EnvironmentSecretStore : ISecretStore, IApiKeyStore
{
    /// <summary>The variable that holds a secret, e.g. <c>gemini</c> → <c>VERA_GEMINI_API_KEY</c>. Dashes become underscores.</summary>
    public static string VariableName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return "VERA_" + name.Trim().ToUpperInvariant().Replace('-', '_') + "_API_KEY";
    }

    public Task<string?> GetAsync(string name, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var value = Environment.GetEnvironmentVariable(VariableName(name));
        return Task.FromResult(string.IsNullOrWhiteSpace(value) ? null : value.Trim());
    }

    public Task SetAsync(string name, string value, CancellationToken ct) =>
        throw new NotSupportedException($"Secrets can't be saved here. Set the environment variable {VariableName(name)} instead, then start VERA again.");

    public Task DeleteAsync(string name, CancellationToken ct) =>
        throw new NotSupportedException($"Secrets can't be removed here. Remove the environment variable {VariableName(name)} instead, then start VERA again.");

    /// <summary>The names of the variables that are set, lower case: <c>VERA_PORTAL_PASSWORD_API_KEY</c> is <c>portal_password</c>.</summary>
    public Task<IReadOnlyList<string>> ListAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        IReadOnlyList<string> names = [.. Environment.GetEnvironmentVariables().Keys.OfType<string>()
            .Where(v => v.StartsWith("VERA_", StringComparison.Ordinal) && v.EndsWith("_API_KEY", StringComparison.Ordinal) && v.Length > "VERA__API_KEY".Length)
            .Where(v => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(v)))
            .Select(v => v["VERA_".Length..^"_API_KEY".Length].ToLowerInvariant())
            .Order(StringComparer.Ordinal)];
        return Task.FromResult(names);
    }
}
