using Vera.Application;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppViewModel _app;

    public SettingsViewModel(AppViewModel app)
    {
        _app = app;
        Setup = new SetupViewModel(app);
        _ = Setup.CheckAsync();
    }

    /// <summary>The model and the permissions, as in the first setup.</summary>
    public SetupViewModel Setup { get; }

    public ThemeViewModel Theme => _app.Theme;

    public bool UsesButtons
    {
        get => !Settings.PictureOnly;
        set => PictureOnly = !value;
    }

    public bool PictureOnly
    {
        get => Settings.PictureOnly;
        set
        {
            if (value != PictureOnly)
            {
                Save(Settings with { PictureOnly = value });
                Raise();
                Raise(nameof(UsesButtons));
            }
        }
    }

    public bool AskBeforeRisky
    {
        get => Settings.AskBeforeRisky;
        set
        {
            if (value != AskBeforeRisky)
            {
                Save(Settings with { AskBeforeRisky = value });
                Raise();
            }
        }
    }

    public Command BackCommand => field ??= new Command(() =>
    {
        // A model that doesn't answer can't test anything.
        if (Setup.IsReady)
        {
            _app.PickApp();
        }
        else
        {
            _app.Show(Setup);
        }
    });

    private UserSettings Settings => _app.Vera.Settings;

    private void Save(UserSettings settings) => _ = _app.Vera.SaveAsync(settings);
}
