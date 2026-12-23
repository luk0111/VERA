using System.Text.Json;

using Vera.Application;

namespace Vera.Desktop.ViewModels;

/// <summary>A page whose test can be saved.</summary>
internal interface ISavablePage
{
    /// <summary>The test as it is now, without a name or a time; null when there is nothing to keep.</summary>
    SavedTest? Snapshot();

    Command SaveCommand { get; }
}

/// <summary>What of the test being made is saved, and its draft.</summary>
internal sealed class TestKeeper(SavedTests saved)
{
    // As JSON: two records with the same lists aren't equal.
    private string? _clean;
    private bool _isDropped;

    // The draft's file and what is in it; null when there is none.
    private string? _draftId;
    private string? _drafted;

    /// <summary>The saved test this one is; null for a new one.</summary>
    public string? SavedId { get; private set; }

    public string? SavedName { get; private set; }

    /// <summary>Starts with another test. The draft of the one before stays where it is.</summary>
    /// <param name="from">What it was opened from, whose file it goes on in; null for a new test. A draft goes on as the draft it is.</param>
    public void Begin(SavedTest? from = null)
    {
        var draft = from is { IsDraft: true } ? from : null;
        (_clean, _isDropped) = (null, false);
        (_draftId, _drafted) = (draft?.Id, draft is null ? null : Json(draft));
        SavedId = draft is null ? from?.Id : draft.DraftOf;
        Refresh();
    }

    /// <summary>Looks at the saved test's file again: it can be renamed meanwhile, or deleted, and then this is a new test.</summary>
    public void Refresh()
    {
        var now = saved.Find(SavedId);
        (SavedId, SavedName) = (now?.Id, now?.Name);
    }

    /// <summary>As it is now it counts as saved.</summary>
    public void Clean(SavedTest? snapshot) => (_clean, _isDropped) = (snapshot is null ? null : Json(snapshot), false);

    /// <summary>It isn't as it was when it was opened or last saved. False for null.</summary>
    public bool IsUnsaved(SavedTest? snapshot) => snapshot is not null && !_isDropped && Json(snapshot) != _clean;

    /// <summary>Writes over the saved test this one is, else a new one. The draft goes.</summary>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written to.</exception>
    public SavedTest Save(SavedTest snapshot, string name)
    {
        var kept = saved.Save(Unnamed(snapshot) with { Name = name, When = DateTimeOffset.Now, Id = SavedId });
        (SavedId, SavedName) = (kept.Id, kept.Name);
        Clean(snapshot);
        DeleteDraft();
        return kept;
    }

    /// <summary>Keeps the draft as the test is now: writes it when something changed, deletes it when nothing is unsaved. Never throws for a file problem.</summary>
    public void KeepDraft(SavedTest? snapshot)
    {
        if (snapshot is null || !IsUnsaved(snapshot))
        {
            DeleteDraft();
            return;
        }

        var now = Json(snapshot);
        if (now == _drafted)
        {
            return;
        }

        try
        {
            var draft = saved.Save(Unnamed(snapshot) with { When = DateTimeOffset.Now, Id = _draftId, IsDraft = true, DraftOf = SavedId });
            (_draftId, _drafted) = (draft.Id, now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The tester goes on writing, and the next time may work.
        }
    }

    /// <summary>The tester doesn't want it: the draft goes, and nothing is unsaved until the next <see cref="Begin"/>.</summary>
    public void Drop()
    {
        _isDropped = true;
        DeleteDraft();
    }

    private void DeleteDraft()
    {
        if (_draftId is null)
        {
            return;
        }

        try
        {
            saved.Delete(_draftId);
            (_draftId, _drafted) = (null, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Tried again the next time.
        }
    }

    // Only what the tester would miss: a name or a time is no change of the test.
    private static SavedTest Unnamed(SavedTest test) => test with { Name = "", When = default, Id = null, IsDraft = false, DraftOf = null };

    private static string Json(SavedTest test) => JsonSerializer.Serialize(Unnamed(test));
}
