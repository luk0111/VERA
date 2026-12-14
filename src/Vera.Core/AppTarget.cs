namespace Vera.Core;

public enum AppPlatform
{
    Desktop,
    Web,

    /// <summary>Only a picture, e.g. an app inside a remote desktop window: there is no list of elements to read.</summary>
    Screen,
}

/// <summary>How VERA looks at the app.</summary>
public enum InteractionMode
{
    /// <summary>Through the operating system's list of buttons and fields.</summary>
    UiTree,

    /// <summary>Through the screenshot alone.</summary>
    Vision,
}

/// <summary>The app under test: started from <see cref="Location"/>, or attached to when <see cref="ProcessId"/> is set.</summary>
/// <param name="Name">The name shown to the tester, e.g. <c>Demo app</c>.</param>
/// <param name="Location">The exe path (desktop) or the URL (web).</param>
/// <param name="Arguments">Command-line arguments for a desktop app, e.g. <c>--bug wrong-password</c>.</param>
/// <param name="ProcessId">Attach to this running process instead of starting a new one.</param>
/// <param name="Mode">How VERA looks at the app; <see cref="InteractionMode.UiTree"/> unless chosen.</param>
/// <param name="ResetCommand">A command that gives the app clean data before it is started again, e.g. for replay. Null when there is none.</param>
/// <param name="Window">Attach to this window of the process (<see cref="RunningAppInfo.Window"/>); 0 lets the adapter choose by <see cref="Name"/>.</param>
public sealed record AppTarget(
    string Name,
    AppPlatform Platform,
    string Location,
    string? Arguments = null,
    int? ProcessId = null,
    nint Window = 0,
    InteractionMode Mode = InteractionMode.UiTree,
    string? ResetCommand = null);