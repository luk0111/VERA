using System.Diagnostics;

using Avalonia.Controls.ApplicationLifetimes;

using Microsoft.Extensions.DependencyInjection;

using Vera.Application;
using Vera.Core;
using Vera.Llm;
#if WINDOWS
using Vera.Adapters.Desktop;
using Notice = Vera.Adapters.Desktop.WindowsNotice;
#else
using Vera.Adapters.Mac;
using Notice = Vera.Adapters.Mac.MacNotice;
#endif

namespace Vera.Desktop.Services;

/// <summary>The real VERA behind the window: the same parts the terminal app uses.</summary>
public sealed class VeraService : IVera
{
    private readonly IServiceProvider _services;
    private readonly UserSettingsStore _store;
    private readonly PrivacyChoices _choices;
    private readonly PrivacyChoice _covered;
    private readonly IApiKeyStore _keys;
    private readonly Notice _notice = new();

    private VeraService(IServiceProvider services, UserSettingsStore store, UserSettings settings)
    {
        (_services, _store, Settings) = (services, store, settings);
        Models = services.GetRequiredService<IReadOnlyList<ConfiguredModel>>();
        Rules = services.GetRequiredService<RiskRules>();
        _choices = services.GetRequiredService<PrivacyChoices>();
        _covered = services.GetRequiredService<PrivacyChoice>();
        _keys = services.GetRequiredService<IApiKeyStore>();
    }

    public IReadOnlyList<ConfiguredModel> Models { get; }

    public ConfiguredModel Model => Models.FirstOrDefault(m => m.ProfileName == Settings.SelectedProfile) ?? Models[0];

    public UserSettings Settings { get; private set; }

    public RiskRules Rules { get; }

    public bool MayUncover => _choices.AllowUncovered;

#if WINDOWS
    public bool IsOwnApp => true;
#else
    public bool IsOwnApp => MacHost.IsApp;
#endif

    public PastTests Past { get; } = new(PastTests.DefaultFolder);

    public SavedTests Saved { get; } = new(SavedTests.DefaultFolder);

    public bool CanSaveKey => _keys is not EnvironmentSecretStore;

    public string KeyVariable => EnvironmentSecretStore.VariableName(Model.NeedsApiKey ? Model.ApiKeyName : "gemini");

    // No picture leaves this computer with a model that runs on it.
    private bool IsHosted => _services.GetRequiredService<Func<string, ChatSession>>()(Model.ProfileName).HidesPersonalData;

    public static async Task<VeraService> StartAsync(IServiceProvider services, UserSettingsStore store) =>
        new(services, store, await store.LoadAsync(CancellationToken.None));

    public IReadOnlyList<RunningAppInfo> Apps() => _services.GetRequiredService<IRunningAppSource>().List();

    private IFrontWindow Front => _services.GetRequiredService<IFrontWindow>();

    private FrontMemory Memory => field ??= new FrontMemory(Apps);

    public RunningAppInfo? InFront() => FrontApps.Match(Apps(), Front.Current(), Memory.App);

    public void NoteFront()
    {
        // A Mac's front window is never VERA's own, so there is nothing to remember there.
#if WINDOWS
        if (Front.Current() is { } front && !WindowsFrontWindow.IsOwn(front))
        {
            Memory.Note(front);
        }
#endif
    }

    public Task ChangeAsync(Func<UserSettings, UserSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Settings = change(Settings);
        return _store.UpdateAsync(change, CancellationToken.None);
    }

    public Task<ConnectionStatus> CheckModelAsync(CancellationToken ct) =>
        _services.GetRequiredService<Func<string, ChatSession>>()(Model.ProfileName).CheckConnectionAsync(ct);

    public Task SaveKeyAsync(string key) => _keys.SetAsync(Model.ApiKeyName, key, CancellationToken.None);

    public async Task<CoverKinds?> CoveredAsync(string app) =>
        IsHosted ? _choices.Apply(await _choices.LoadAsync(app, CancellationToken.None) ?? CoverKinds.Default) : null;

    public Task CoverAsync(string app, CoverKinds kinds)
    {
        _covered.Kinds = _choices.Apply(kinds);
        return _choices.SaveAsync(app, _covered.Kinds, CancellationToken.None);
    }

    public async Task<ITestSession> OpenAsync(RunningAppInfo app)
    {
        (_services.GetRequiredService<IRunningAppSource>() as IPickedWindows)?.Picked(app.ProcessId);

        // Before the first picture of the app is taken.
        _covered.Kinds = await CoveredAsync(app.Name) ?? CoverKinds.None;
        return _services.GetRequiredService<Func<ConfiguredModel, InteractionMode, RunningAppInfo, ITestSession>>()(
            Model, Settings.PictureOnly ? InteractionMode.Vision : InteractionMode.UiTree, app);
    }

    /// <summary>Where the app's window is, in the units <see cref="Views.BesideApp"/> works in; null when it can't be known.</summary>
    public ScreenRect? PlaceOf(RunningAppInfo app) => _services.GetRequiredService<Func<RunningAppInfo, ScreenRect?>>()(app);

    /// <summary>What tests see and click through.</summary>
    public FloatingScreen Screen => _services.GetRequiredService<FloatingScreen>();

    public IReadOnlyList<PermissionInfo> Permissions()
    {
#if WINDOWS
        return [];
#else
        return !OperatingSystem.IsMacOS() ? [] :
        [
            new PermissionInfo("Accessibility", "To find and press the app's buttons", Needed: true, MacPermissions.Accessibility, () =>
            {
                MacPermissions.AskForAccessibility();
                OpenPrivacySettings("Privacy_Accessibility");
            }),
            new PermissionInfo("Screen Recording", "To see the app you test", Needed: true, MacPermissions.ScreenRecording, () =>
            {
                MacPermissions.AskForScreenRecording();
                OpenPrivacySettings("Privacy_ScreenCapture");
            }),
            new PermissionInfo("Input Monitoring", "To let Esc stop a test", Needed: false, MacPermissions.InputMonitoring, () =>
            {
                MacPermissions.AskForInputMonitoring();
                OpenPrivacySettings("Privacy_ListenEvent");
            }),
        ];
#endif
    }

    public void Restart()
    {
#if !WINDOWS
        if (IsOwnApp)
        {
            MacHost.OpenAgain();
            (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
        }
#endif
    }

    public async Task<IDisposable?> WatchEscAsync(Action pressed)
    {
        try
        {
#if WINDOWS
            return await StopKey.StartAsync(pressed);
#else
            // Only when it is already allowed: a system question must not pop up in the middle of a test.
            return OperatingSystem.IsMacOS() && MacPermissions.InputMonitoring ? await MacStopKey.StartAsync(pressed) : null;
#endif
        }
        catch (InvalidOperationException)
        {
            // The Stop button still works.
            return null;
        }
    }

    public void Notify(string title, string text) => _notice.Show(title, text);

    public Task ClearNoticeAsync(CancellationToken ct) => _notice.ClearAsync(ct);

    public void Chime() => Notice.Chime();

#if !WINDOWS
    private static void OpenPrivacySettings(string page)
    {
        using var opened = Process.Start(new ProcessStartInfo("/usr/bin/open", $"x-apple.systempreferences:com.apple.preference.security?{page}"));
    }
#endif
}
