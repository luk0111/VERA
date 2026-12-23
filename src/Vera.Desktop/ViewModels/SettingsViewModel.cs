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

    /// <summary>Has what can also be changed outside this page.</summary>
    public AppViewModel App => _app;

    public LookViewModel Look => field ??= new LookViewModel(_app.Vera);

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

    /// <summary>The computer says when a test is done, and makes a sound when VERA has a question.</summary>
    public bool TellWhenDone
    {
        get => Settings.Notify;
        set
        {
            if (value != TellWhenDone)
            {
                Save(Settings with { Notify = value });
                Raise();
            }
        }
    }

    private UserSettings Settings => _app.Vera.Settings;

    private void Save(UserSettings settings) => _ = _app.Vera.SaveAsync(settings);
}
