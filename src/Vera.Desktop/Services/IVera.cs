using Vera.Application;
using Vera.Core;
using Vera.Llm;

namespace Vera.Desktop.Services;

/// <summary>Something macOS has to allow before VERA can work.</summary>
/// <param name="Needed">False when VERA works without it, only less well.</param>
/// <param name="Ask">Makes the system ask, and opens the place where it is turned on.</param>
public sealed record PermissionInfo(string Name, string Why, bool Needed, bool Allowed, Action Ask);

/// <summary>Everything the window needs from VERA. A made-up one stands in for it in tests.</summary>
public interface IVera
{
    IReadOnlyList<ConfiguredModel> Models { get; }

    /// <summary>The model in use: the saved one, else the first.</summary>
    ConfiguredModel Model { get; }

    UserSettings Settings { get; }

    /// <summary>Words that make a step risky.</summary>
    RiskRules Rules { get; }

    /// <summary>False when the company requires private text to stay covered.</summary>
    bool MayUncover { get; }

    /// <summary>Opened as an app of its own on a Mac, not from a terminal: permissions are given to VERA itself.</summary>
    bool IsOwnApp { get; }

    /// <summary>Closes VERA and opens it again. Only when <see cref="IsOwnApp"/>.</summary>
    void Restart();

    PastTests Past { get; }

    SavedTests Saved { get; }

    /// <summary>False where there is no password store (Linux): the key comes from the environment variable <see cref="KeyVariable"/>.</summary>
    bool CanSaveKey { get; }

    string KeyVariable { get; }

    IReadOnlyList<PermissionInfo> Permissions();

    IReadOnlyList<RunningAppInfo> Apps();

    /// <summary>The app of <see cref="Apps"/> that is in front of VERA; null when it can't be told.</summary>
    RunningAppInfo? InFront();

    /// <summary>Remembers the app in front, for <see cref="InFront"/>. Cheap, so it can be called every second.</summary>
    void NoteFront();

    /// <summary>Changes <see cref="Settings"/> at once, and saves only that change: the terminal VERA may have saved others.</summary>
    Task ChangeAsync(Func<UserSettings, UserSettings> change);

    /// <summary>Asks the model whether it can be used now.</summary>
    Task<ConnectionStatus> CheckModelAsync(CancellationToken ct);

    Task SaveKeyAsync(string key);

    /// <summary>What is covered on this app's pictures; null when the model runs on this computer, so nothing leaves it.</summary>
    Task<CoverKinds?> CoveredAsync(string app);

    Task CoverAsync(string app, CoverKinds kinds);

    /// <summary>Starts a test of the app the tester picked, with what they chose to cover for it already in use.</summary>
    Task<ITestSession> OpenAsync(RunningAppInfo app);

    /// <summary>Calls <paramref name="pressed"/> on Esc, wherever it is pressed, until the result is disposed. Null when the system doesn't allow it.</summary>
    Task<IDisposable?> WatchEscAsync(Action pressed);

    /// <summary>Shows a notification of the computer's own. Never while a test runs or VERA writes steps: it could get into the app's pictures.</summary>
    void Notify(string title, string text);

    /// <summary>Takes away the last notification, before VERA looks at an app again.</summary>
    /// <returns>Done when it is no longer on the screen, some seconds at most, and at once when there is none.</returns>
    Task ClearNoticeAsync(CancellationToken ct);

    /// <summary>The computer's sound for something that needs an answer.</summary>
    void Chime();
}
