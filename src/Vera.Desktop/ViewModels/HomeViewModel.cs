using Vera.Application;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>The front page: VERA's name, and the way to a test.</summary>
public sealed class HomeViewModel(AppViewModel app) : ObservableObject
{
    private SavedTest? _draft = NewestDraft(app);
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

    public Command GoOnCommand => field ??= new Command(GoOnAsync, () => _draft is not null);

    public Command PastCommand => app.PastCommand;

    public Command SettingsCommand => app.SettingsCommand;

    // The others are among the saved tests, and one that another window is writing would hide an older one nobody has.
    private static SavedTest? NewestDraft(AppViewModel app) =>
        app.Vera.Saved.List().FirstOrDefault(t => t.IsDraft && !app.Keeper.Has(t) && !app.Vera.Saved.IsTakenElsewhere(t.Id!));

    private async Task GoOnAsync()
    {
        Notice = await SavedOpener.OpenAsync(app, _draft!);
        if (Notice is not null && !app.Vera.Saved.Exists(_draft!.Id))
        {
            // Another window saved, ran or deleted it.
            _draft = NewestDraft(app);
            Raise(nameof(GoOnText));
            GoOnCommand.Refresh();
        }
    }
}
