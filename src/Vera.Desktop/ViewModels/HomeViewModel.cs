using Vera.Application;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>The front page: VERA's name, and the way to a test.</summary>
public sealed class HomeViewModel(AppViewModel app) : ObservableObject
{
    // The newest one: the others are among the saved tests.
    private readonly SavedTest? _draft = app.Vera.Saved.List().FirstOrDefault(t => t.IsDraft && !app.Keeper.Has(t));

    private string? _notice;

    /// <summary>The test that VERA or the computer stopped in the middle of; null when there is none.</summary>
    public string? GoOnText => _draft is null ? null : $"Go on with “{AppViewModel.NameFor(_draft)}”";

    /// <summary>Why that test can't be opened now.</summary>
    public string? Notice
    {
        get => _notice;
        private set => Set(ref _notice, value);
    }

    public Command StartCommand => field ??= new Command(app.StartTestingAsync);

    // Another window can have gone on with it since this page opened.
    public Command GoOnCommand => field ??= new Command(async () =>
        Notice = await SavedOpener.OpenAsync(app, app.Vera.Saved.Find(_draft!.Id) ?? _draft), () => _draft is not null);

    public Command PastCommand => app.PastCommand;

    public Command SettingsCommand => app.SettingsCommand;
}
