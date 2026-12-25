using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Adapters.Mac;

/// <summary>
/// Keeps secrets in the Mac's Keychain, as passwords of the service <c>VERA</c>. A secret that isn't saved there is read from its
/// environment variable (<see cref="EnvironmentSecretStore"/>), as before.
/// </summary>
/// <remarks>
/// It goes through Apple's <c>security</c> tool: the Keychain remembers which program saved a password, and VERA is another program after
/// every build, so reading it directly would ask for the Mac's password each time. As with Windows Credential Manager, other programs the
/// tester runs could read it too. Values go to the tool through its input, never its arguments, which any program can see.
/// </remarks>
/// <param name="keychain">Another keychain file than the tester's own, for tests.</param>
public sealed partial class MacKeychainSecretStore(string? keychain = null) : ISecretStore, IApiKeyStore
{
    private const string Tool = "/usr/bin/security";
    private const string Service = "VERA";
    private const int NotFound = 44;

    // The tool reads lines of 4096 characters, and the value is a third longer once written as base64.
    private const int MaxBytes = 2048;

    // The tool shows text with other than plain letters as hex, so values are kept in base64. One typed in Keychain Access has no mark.
    private const string Mark = "vera-base64:";

    private readonly EnvironmentSecretStore _environment = new();

    private string[] Keychain => keychain is null ? [] : [keychain];

    public async Task<string?> GetAsync(string name, CancellationToken ct)
    {
        CheckName(name);
        var (exit, output) = await RunAsync(["find-generic-password", "-s", Service, "-a", name.Trim(), "-w", .. Keychain], null, ct).ConfigureAwait(false);
        var value = exit == 0 ? Decode(output.TrimEnd('\n')) : null;
        if (!string.IsNullOrEmpty(value))
        {
            return value;
        }

        return await _environment.GetAsync(name, ct).ConfigureAwait(false)
            ?? (exit is 0 or NotFound ? null : throw Failed("read", exit));
    }

    public async Task SetAsync(string name, string value, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        CheckName(name);
        var bytes = Encoding.UTF8.GetBytes(value);
        if (bytes.Length > MaxBytes)
        {
            throw new ArgumentException($"That is too long to save: at most {MaxBytes} characters.", nameof(value));
        }

        var file = keychain is null ? "" : $" \"{keychain}\"";
        var (exit, _) = await RunAsync(
            ["-i"], $"add-generic-password -U -s {Service} -a {name.Trim()} -w {Mark}{Convert.ToBase64String(bytes)}{file}\n", ct).ConfigureAwait(false);

        // Read it back: the tool doesn't always say that a command from its input failed.
        var (read, saved) = await RunAsync(["find-generic-password", "-s", Service, "-a", name.Trim(), "-w", .. Keychain], null, ct).ConfigureAwait(false);
        if (read != 0 || Decode(saved.TrimEnd('\n')) != value)
        {
            throw Failed("save", exit == 0 ? read : exit);
        }
    }

    public async Task DeleteAsync(string name, CancellationToken ct)
    {
        CheckName(name);
        var (exit, _) = await RunAsync(["delete-generic-password", "-s", Service, "-a", name.Trim(), .. Keychain], null, ct).ConfigureAwait(false);
        if (exit is not (0 or NotFound))
        {
            throw Failed("remove", exit);
        }
    }

    /// <summary>The saved names and those of the environment variables, never values.</summary>
    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken ct)
    {
        // Without -d it gives what the passwords are for, not the passwords.
        var (exit, output) = await RunAsync(["dump-keychain", .. Keychain], null, ct).ConfigureAwait(false);
        if (exit != 0)
        {
            throw Failed("read", exit);
        }

        var saved = output.Split("keychain: ")
            .Where(item => item.Contains($"\"svce\"<blob>=\"{Service}\"", StringComparison.Ordinal))
            .Select(item => Account().Match(item).Groups[1].Value)
            .Where(n => n.Length > 0);
        return [.. saved.Union(await _environment.ListAsync(ct).ConfigureAwait(false), StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    // The same characters a {{secret:name}} placeholder allows. Not first a dash: the tool would take it as an option.
    [GeneratedRegex(@"^[A-Za-z0-9_.][A-Za-z0-9_.\-]*\z")]
    private static partial Regex Name();

    [GeneratedRegex("\"acct\"<blob>=\"([^\"]+)\"")]
    private static partial Regex Account();

    private static void CheckName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Name().IsMatch(name.Trim()))
        {
            throw new ArgumentException("Use only letters, digits, _ . and - in the name, e.g. portal-password.", nameof(name));
        }
    }

    private static string Decode(string saved) =>
        saved.StartsWith(Mark, StringComparison.Ordinal) ? Encoding.UTF8.GetString(Convert.FromBase64String(saved[Mark.Length..])) : saved;

    private static InvalidOperationException Failed(string what, int exit) =>
        new($"VERA couldn't {what} it in your Mac's Keychain (error {exit}). Check in the app Keychain Access that it is unlocked, then try again.");

    private async Task<(int Exit, string Output)> RunAsync(string[] arguments, string? input, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (keychain is not null && !File.Exists(keychain))
        {
            // The tool would use the tester's own keychain instead, without saying so.
            throw new InvalidOperationException("That Keychain file doesn't exist.");
        }

        using var process = Process.Start(new ProcessStartInfo(Tool, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true, // Not shown: it could repeat the command.
        })!;

        // At once, so the tool can't wait for more.
        await process.StandardInput.WriteAsync(input.AsMemory(), CancellationToken.None).ConfigureAwait(false);
        process.StandardInput.Close();
        var error = process.StandardError.ReadToEndAsync(ct);
        try
        {
            var output = await process.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
            await error.ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw;
        }
    }
}
