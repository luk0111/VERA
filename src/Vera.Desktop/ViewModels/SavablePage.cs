using Vera.Application;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>What the pages with a Save button share: saving, and saying what came of it.</summary>
public abstract class SavablePage(AppViewModel app) : ObservableObject, ISavablePage
{
    private string? _savedNote;
    private string? _saveProblem;

    /// <summary>That the test is saved; null once it changes.</summary>
    public string? SavedNote
    {
        get => _savedNote;
        private set => Set(ref _savedNote, value);
    }

    /// <summary>Why the test couldn't be saved; null once it changes.</summary>
    public string? SaveProblem
    {
        get => _saveProblem;
        internal set => Set(ref _saveProblem, value);
    }

    public Command SaveCommand => field ??= new Command(SaveAsync, () => CanSave);

    public abstract SavedTest? Snapshot();

    private protected virtual bool CanSave => true;

    /// <summary>Knows which saved test this page's is.</summary>
    private protected virtual TestKeeper Keeper => app.Keeper;

    /// <summary>When the run started that this page shows; null on a page where the test is made.</summary>
    private protected virtual DateTimeOffset? Ran => null;

    /// <summary>What the tester called the run that this page shows; a question for a name starts with it.</summary>
    private protected virtual string? OwnName => null;

    private protected virtual void Saved(SavedTest test)
    {
    }

    /// <summary>The test or its saved one changed, so what was said about saving it isn't true any more.</summary>
    internal void ClearSaved() => (SavedNote, SaveProblem) = (null, null);

    private async Task SaveAsync()
    {
        ClearSaved();
        if (Snapshot() is not { } snapshot)
        {
            return;
        }

        var keeper = Keeper;
        keeper.Refresh();
        var before = keeper.SavedId;
        var (saved, problem) = await app.SaveTestAsync(snapshot, keeper, Ran, ownName: OwnName);
        SaveProblem = problem;
        if (saved is not null)
        {
            SavedNote = saved.Id == before ? "Saved." : $"Saved as “{saved.Name}”. You find it under Saved tests.";
            Saved(saved);
        }
    }
}
