using Vera.Application;
using Vera.Desktop.Services;
using Vera.Llm;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

public sealed record ModelChoice(ConfiguredModel Model)
{
    public string Name { get; } = Words.ModelName(Model);
}

/// <summary>Which AI VERA uses, its key, and whether it answers. Shown in the setup and in Settings.</summary>
public sealed class ModelViewModel : ObservableObject
{
    public static Uri GeminiKeyPage { get; } = new("https://aistudio.google.com/apikey");

    private readonly IVera _vera;
    private ModelChoice _selected;
    private string _key = "";
    private string? _problem;
    private bool _isChecking;
    private bool _isConnected;
    private int _check;

    public ModelViewModel(IVera vera)
    {
        _vera = vera;
        Choices = [.. vera.Models.Select(m => new ModelChoice(m))];
        _selected = Choices.First(c => c.Model == vera.Model);
    }

    /// <summary>The answer to "can it be used" changed.</summary>
    public event EventHandler? Checked;

    public IReadOnlyList<ModelChoice> Choices { get; }

    /// <summary>Picking one saves it and checks it.</summary>
    public ModelChoice Selected
    {
        get => _selected;
        set
        {
            // The list clears its selection while it is being closed.
            if (value is not null && Set(ref _selected, value))
            {
                Raise(nameof(AsksForKey));
                Raise(nameof(NeedsVariable));
                Unwatched.Start(PickAsync(value.Model));
            }
        }
    }

    public bool AsksForKey => Selected.Model.NeedsApiKey && _vera.CanSaveKey;

    /// <summary>Without a password store the key can't be typed here.</summary>
    public bool NeedsVariable => Selected.Model.NeedsApiKey && !_vera.CanSaveKey;

    public string VariableHelp => $"VERA gets the key from this computer's environment variable {_vera.KeyVariable}. Close VERA, set the variable, and start VERA again.";

    public string Key
    {
        get => _key;
        set
        {
            if (Set(ref _key, value ?? ""))
            {
                SaveKeyCommand.Refresh();
            }
        }
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (Set(ref _isChecking, value))
            {
                Raise(nameof(Status));
            }
        }
    }

    public bool IsConnected
    {
        get => _isConnected;
        private set => Set(ref _isConnected, value);
    }

    public string Status => IsChecking ? "Checking…" : IsConnected ? "Ready" : _problem ?? "Not checked yet";

    public Command CheckCommand => field ??= new Command(CheckAsync);

    public Command SaveKeyCommand => field ??= new Command(SaveKeyAsync, () => !string.IsNullOrWhiteSpace(Key));

    public async Task CheckAsync()
    {
        // Only the last check counts: a slow answer about the model picked before must not say the new one is ready.
        var check = ++_check;
        IsChecking = true;
        ConnectionStatus status;
        try
        {
            status = await _vera.CheckModelAsync(CancellationToken.None);
        }
#pragma warning disable CA1031 // Whatever goes wrong, the tester can read it here and check again.
        catch (Exception e)
#pragma warning restore CA1031
        {
            status = new ConnectionStatus(ConnectionStatusKind.Unreachable, ModelErrors.Describe(e, _vera.Model));
        }

        if (check != _check)
        {
            return;
        }

        (_problem, IsConnected) = (Words.WithoutTerminalMenu(status.Message), status.Kind == ConnectionStatusKind.Connected);
        IsChecking = false;
        Raise(nameof(Status));
        Checked?.Invoke(this, EventArgs.Empty);
    }

    private async Task PickAsync(ConfiguredModel model)
    {
        await _vera.ChangeAsync(s => s with { SelectedProfile = model.ProfileName });
        await CheckAsync();
    }

    private async Task SaveKeyAsync()
    {
        // Not kept in the window a moment longer than needed.
        var key = Key.Trim();
        Key = "";
        try
        {
            await _vera.SaveKeyAsync(key);
        }
#pragma warning disable CA1031 // The message says why it couldn't be saved; it never holds the key.
        catch (Exception e)
#pragma warning restore CA1031
        {
            (_problem, IsConnected) = (e.Message, false);
            Raise(nameof(Status));
            return;
        }

        await CheckAsync();
    }
}
