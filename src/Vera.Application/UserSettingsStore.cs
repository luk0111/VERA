namespace Vera.Application;

/// <summary>The tester's choices between runs. API keys are never here; they live in the secret store.</summary>
/// <param name="SelectedProfile">The model's profile name; null for the first one.</param>
/// <param name="ShowDetails">The window shows what VERA is doing during a test.</param>
/// <param name="PictureOnly">The window works from the picture only (Pure Computer Vision) instead of the app's own buttons.</param>
/// <param name="AskBeforeRisky">The window asks before a click that may send, change or delete something.</param>
/// <param name="FloatingIcon">VERA's icon shows on the screen, over other apps.</param>
/// <param name="IconX">Where the tester left the icon, across the screens; null until it is moved.</param>
/// <param name="IconY">Where the tester left the icon, down the screens; null until it is moved.</param>
/// <param name="Notify">The computer tells the tester when a test is done, and makes a sound when VERA has a question.</param>
public sealed record UserSettings(
    string? SelectedProfile = null, bool ShowDetails = false, bool PictureOnly = false, bool AskBeforeRisky = true,
    bool FloatingIcon = true, int? IconX = null, int? IconY = null, bool Notify = true);

/// <summary>Keeps <see cref="UserSettings"/> in one file, shared by the terminal and the window.</summary>
public sealed class UserSettingsStore(string path) : IDisposable
{
    private readonly SavedFile<UserSettings> _file = new(path, () => new UserSettings());

    /// <summary><c>settings.json</c> under the user's application data folder (<c>%APPDATA%\VERA</c> on Windows).</summary>
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VERA", "settings.json");

    /// <summary>The saved choices; the defaults when there is no file or it can't be read.</summary>
    public Task<UserSettings> LoadAsync(CancellationToken ct) => _file.LoadAsync(ct);

    /// <summary>
    /// Changes what is in the file now, so a choice the other VERA (window or terminal) saved meanwhile stays.
    /// Best effort: when the file can't be written, the choices still apply until VERA closes.
    /// </summary>
    public Task UpdateAsync(Func<UserSettings, UserSettings> change, CancellationToken ct) => _file.UpdateAsync(change, ct);

    public void Dispose() => _file.Dispose();
}
