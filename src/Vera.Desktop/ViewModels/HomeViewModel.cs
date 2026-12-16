using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>The front page: VERA's name, and the way to a test.</summary>
public sealed class HomeViewModel(AppViewModel app) : ObservableObject
{
    public Command StartCommand => field ??= new Command(app.StartTestingAsync);

    public Command PastCommand => app.PastCommand;

    public Command SettingsCommand => app.SettingsCommand;
}
