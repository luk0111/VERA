using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>What VERA needs before the first test: an AI that answers and, on a Mac, the system's permissions.</summary>
public sealed class SetupViewModel : ObservableObject
{
    private readonly AppViewModel _app;
    private IReadOnlyList<PermissionRow> _permissions = [];

    public SetupViewModel(AppViewModel app)
    {
        _app = app;
        Model = new ModelViewModel(app.Vera);
        Model.Checked += (_, _) => Refresh();
        ReadPermissions();
    }

    public ModelViewModel Model { get; }

    public IReadOnlyList<PermissionRow> Permissions
    {
        get => _permissions;
        private set => Set(ref _permissions, value);
    }

    public bool HasPermissions => Permissions.Count > 0;

    public bool IsReady => Model.IsConnected && Permissions.All(p => p.Allowed || !p.Needed);

    public string RestartHelp => _app.Vera.IsOwnApp
        ? "Turn on VERA in the list, then choose Restart VERA. If VERA is already on there, it was turned on for an older version: select it, remove it with the − button, then choose Allow again."
        : "Turn on the app you started VERA from, e.g. Terminal or Rider. Then close that app and start VERA again: a Mac only notices it then.";

    /// <summary>macOS tells an app about a new permission only after it starts again.</summary>
    public bool NeedsRestart => Permissions.Any(p => p.Needed && !p.Allowed);

    /// <summary>Started from a terminal, the terminal is what has to start again.</summary>
    public bool CanRestart => NeedsRestart && _app.Vera.IsOwnApp;

    public Command RestartCommand => field ??= new Command(_app.Vera.Restart);

    public Command CheckCommand => field ??= new Command(CheckAsync);

    public Command StartCommand => field ??= new Command(_app.StartTestingAsync, () => IsReady);

    public async Task CheckAsync()
    {
        ReadPermissions();
        await Model.CheckAsync();
    }

    /// <summary>Notices what was allowed in System Settings meanwhile; the window calls it every second.</summary>
    public void Tick()
    {
        // Only when something changed: new rows would take a button away while it is pressed.
        if (!_app.Vera.Permissions().Select(p => p.Allowed).SequenceEqual(Permissions.Select(p => p.Allowed)))
        {
            ReadPermissions();
        }
    }

    private void ReadPermissions()
    {
        Permissions = [.. _app.Vera.Permissions().Select(p => new PermissionRow(p))];
        Refresh();
    }

    private void Refresh()
    {
        Raise(nameof(IsReady));
        Raise(nameof(NeedsRestart));
        Raise(nameof(CanRestart));
        Raise(nameof(HasPermissions));
        StartCommand.Refresh();
    }
}

/// <summary>One permission, with the button that asks for it.</summary>
public sealed class PermissionRow(PermissionInfo permission)
{
    public string Name { get; } = permission.Needed ? permission.Name : $"{permission.Name} (optional)";

    public string Why { get; } = permission.Why;

    public bool Needed { get; } = permission.Needed;

    public bool Allowed { get; } = permission.Allowed;

    public Command AllowCommand => field ??= new Command(permission.Ask);
}
