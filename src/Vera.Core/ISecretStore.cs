namespace Vera.Core;

/// <summary>
/// Holds the real values behind <c>{{secret:name}}</c> placeholders, e.g. a test account's password, in Windows Credential Manager.
/// Model API keys have their own <see cref="IApiKeyStore"/>. For now both are kept in the same place under the same names
/// (<c>VERA/&lt;name&gt;</c>), so <c>GetAsync("gemini")</c> here still returns the key: only the check in Run steps keeps it out of the app
/// (<c>apiKeyNames</c> in <c>StepRunner</c>). Don't rely on this store to keep keys away until test secrets get their own names.
/// </summary>
public interface ISecretStore
{
    /// <summary>Returns the secret's value, or null when there is no secret with that name.</summary>
    Task<string?> GetAsync(string name, CancellationToken ct);

    /// <summary>Saves the secret, replacing any earlier value.</summary>
    /// <exception cref="NotSupportedException">The store is read-only. The message says how to set the secret instead.</exception>
    Task SetAsync(string name, string value, CancellationToken ct);

    /// <summary>Removes the secret. Nothing happens when there is none.</summary>
    /// <exception cref="NotSupportedException">The store is read-only. The message says how to remove the secret instead.</exception>
    Task DeleteAsync(string name, CancellationToken ct);

    /// <summary>The names of the saved secrets, never their values.</summary>
    Task<IReadOnlyList<string>> ListAsync(CancellationToken ct);
}

/// <summary>
/// Holds the API keys of the models VERA talks to, e.g. Gemini's. For now it is kept in the same place as the test secrets
/// (<c>VERA/&lt;name&gt;</c>), so saved keys keep working.
/// </summary>
public interface IApiKeyStore
{
    /// <summary>Returns the key, or null when none is saved under that name.</summary>
    Task<string?> GetAsync(string name, CancellationToken ct);

    /// <summary>Saves the key, replacing any earlier one.</summary>
    /// <exception cref="NotSupportedException">The store is read-only. The message says how to set the key instead.</exception>
    Task SetAsync(string name, string value, CancellationToken ct);

    /// <summary>Removes the key. Nothing happens when there is none.</summary>
    /// <exception cref="NotSupportedException">The store is read-only.</exception>
    Task DeleteAsync(string name, CancellationToken ct);
}
