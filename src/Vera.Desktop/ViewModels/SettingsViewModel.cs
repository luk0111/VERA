using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppViewModel _app;

    public SettingsViewModel(AppViewModel app)
    {
        _app = app;
        Setup = new SetupViewModel(app);
        Unwatched.Start(Setup.CheckAsync());
    }

    /// <summary>The model and the permissions, as in the first setup.</summary>
    public SetupViewModel Setup { get; }

    public ThemeViewModel Theme => _app.Theme;

    public LookViewModel Look => field ??= new LookViewModel(_app.Vera);

    public bool AskBeforeRisky
    {
        get => _app.Vera.Settings.AskBeforeRisky;
        set
        {
            if (value != AskBeforeRisky)
            {
                Unwatched.Start(_app.Vera.ChangeAsync(s => s with { AskBeforeRisky = value }));
                Raise();
            }
        }
    }
}
