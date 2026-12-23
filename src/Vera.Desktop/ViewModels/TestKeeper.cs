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

    // Drafts of the tests before, whose files couldn't be deleted yet.
    private HashSet<string> _undeleted = [];

    // Of the saved test that this one isn't any more.
    private string? _nameBefore;

    // The saved test that was deleted under this one and can still come back, and what counted as saved then.
    private (string Id, string? Name, string? Clean)? _forgotten;

    // The saved test that another window is changing too, since its draft was opened here as a copy.
    private string? _shared;

    // When this test was opened or last saved.
    private DateTimeOffset _seen;

    /// <summary>The saved test this one is; null for a new one.</summary>
    public string? SavedId { get; private set; }

    public string? SavedName { get; private set; }

    /// <summary>What a question for a name starts with; null when only the test itself can tell.</summary>
    public string? StartName => SavedName ?? _nameBefore;

    /// <summary>The test that ran, without a name or a time.</summary>
    public static SavedTest Of(PastTest ran) => new("", ran.App, default, ran.Name)
    {
        Steps = [.. ran.Steps.Where(s => !s.Replaced).Select(s => s.Text)],
        LookAgain = ran.Unfinished,
        ProposedByVera = ran.ProposedByVera,
        Sheet = ran.Sheet,
        Talk = ran.Talk,
    };

    /// <summary>The saved test that Save writes over when this run is opened again; null when it would be a new one.</summary>
    public static SavedTest? KeptOf(PastTest ran, SavedTests saved)
    {
        var keeper = new TestKeeper(saved);
        keeper.Begin(ran);

        // Its file can't be read right now: the run's steps are the closest there are.
        return keeper.SavedId is null ? null : saved.Find(keeper.SavedId) ?? Of(ran);
    }

    /// <summary>For the test that takes this one's place. This one goes on knowing its own: a question about it can still be open.</summary>
    public TestKeeper Next() => new(saved) { _draftId = _draftId, _undeleted = _undeleted, _shared = _shared };

    /// <summary>Starts with another test. The draft of the one before goes: nobody gets here without having asked about it.</summary>
    /// <param name="from">What it was opened from, whose file it goes on in; null for a new test. A draft goes on as the draft it is, or as a copy when another window is writing it.</param>
    public void Begin(SavedTest? from = null)
    {
        if (from is not { IsDraft: true })
        {
            Begin(from?.Id, from?.Name);
            return;
        }

        Begin(from.DraftOf, name: null, from);
        LeaveNewer(from.When, from);
    }

    /// <summary>Goes on with a test that ran, in the file of the saved test it is of unless that one is ahead: see <see cref="LeaveNewer(PastTest)"/>.</summary>
    /// <remarks>One that isn't in the past tests is the test before, and goes on in its draft: that is all there is of it.</remarks>
    public void Begin(PastTest ran)
    {
        Begin(ran.SavedId, ran.Title, keepsDraft: ran.File is null);
        LeaveNewer(ran);
    }

    /// <summary>Goes on as a new test when the saved one is ahead of this run of it, so that Save never goes over newer steps, nor over those the run left out.</summary>
    public void LeaveNewer(PastTest ran) => LeaveNewer(Since(ran), Of(ran));

    /// <summary>Looks at the saved test's file again: it can be renamed meanwhile, or deleted, and then this is a new test.</summary>
    public void Refresh()
    {
        if (saved.Find(SavedId) is { } now)
        {
            SavedName = now.Name;
        }
        else if (!saved.Exists(SavedId))
        {
            // Only then: one that is there can be held by a virus scanner for a moment.
            (SavedId, SavedName) = (null, null);
        }
    }

    /// <summary>
    /// The saved test as it is now, when a run of it must not take its place: it was changed after the run started, or VERA took another way in the run, and
    /// what was planned after that is only in the saved test. Else null.
    /// </summary>
    /// <param name="run">Null when it didn't run. Then only what another window saved over the test of its draft counts, when this one is a copy of that draft.</param>
    /// <exception cref="IOException">It is there but can't be read, so nobody knows.</exception>
    public SavedTest? AheadOf(PastTest? run) => ChangedSince(Since(run));

    // With another way the saved test is ahead whenever it was saved.
    private static DateTimeOffset? Since(PastTest? run) => run?.Steps.Any(s => s.Replaced) == true ? DateTimeOffset.MinValue : run?.When;

    private SavedTest? ChangedSince(DateTimeOffset? run)
    {
        var since = SavedId == _shared && (run is null || run > _seen) ? _seen : run;
        if (SavedId is null || since is null)
        {
            return null;
        }

        var now = saved.Find(SavedId) ?? throw new IOException("The saved test can't be read right now. Try again in a moment.");
        return now.When > since ? now : null;
    }

    /// <summary>Its saved test is deleted: from now on this is a new one, and nothing of it is saved.</summary>
    public void Forget()
    {
        if (SavedId is not null)
        {
            _forgotten = (SavedId, SavedName, _clean);
            (SavedId, SavedName, _nameBefore, _clean) = (null, null, SavedName, null);
        }
    }

    /// <summary>The saved test with this Id is back: when it is the one this test forgot, this one is it again, unless it was saved as another meanwhile.</summary>
    public void Remember(string id)
    {
        if (SavedId is null && _forgotten is { } was && was.Id == id)
        {
            (SavedId, SavedName, _nameBefore, _clean, _forgotten) = (was.Id, was.Name, null, was.Clean, null);
        }
    }

    /// <summary>They test the same. What was said and the notes beside the steps can differ: a run doesn't have all of that.</summary>
    public static bool IsSame(SavedTest one, SavedTest other)
    {
        static SavedTest Bare(SavedTest test) => test with { Note = null, LeftOut = [], Talk = null };
        return Json(Bare(one)) == Json(Bare(other));
    }

    /// <summary>As it is now it counts as saved.</summary>
    public void Clean(SavedTest? snapshot) => (_clean, _isDropped) = (snapshot is null ? null : Json(snapshot), false);

    /// <summary>It isn't as it was when it was opened or last saved. False for null.</summary>
    public bool IsUnsaved(SavedTest? snapshot) => snapshot is not null && !_isDropped && Json(snapshot) != _clean;

    /// <summary>It was opened or last saved with these steps, whatever else of it changed.</summary>
    public bool HasSteps(IReadOnlyList<string> steps) => _clean is not null && JsonSerializer.Deserialize<SavedTest>(_clean)!.Steps.SequenceEqual(steps);

    /// <summary>It is the draft of the test being made, or of one before that the tester didn't want and whose file couldn't be deleted yet.</summary>
    public bool Has(SavedTest draft) => draft.Id is { } id && (id == _draftId || _undeleted.Contains(id));

    /// <summary>The draft of the test being made is there.</summary>
    public bool HasDraft => saved.Exists(_draftId);

    /// <summary>Writes over the saved test this one is, else a new one. Another name makes a new one too. The draft goes.</summary>
    /// <param name="asNew">Leaves the saved test as it is: from now on this one is another.</param>
    /// <exception cref="IOException">The file couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder can't be written to.</exception>
    public SavedTest Save(SavedTest snapshot, string name, bool asNew = false)
    {
        if (SavedName is null)
        {
            // Its file couldn't be read before, and maybe can now.
            Refresh();
        }

        asNew |= !IsCalled(name);
        var before = saved.Find(SavedId);

        // Only the page where a condition was left out knows it. With the same sheet it is still left out.
        var leftOut = snapshot.LeftOut.Count == 0 && before is not null && Json(before.Sheet) == Json(snapshot.Sheet) ? before.LeftOut : snapshot.LeftOut;
        var kept = saved.Save(Unnamed(snapshot) with { Name = name, When = DateTimeOffset.Now, Id = asNew ? null : SavedId, LeftOut = leftOut });
        (SavedId, SavedName, _seen) = (kept.Id, kept.Name, kept.When);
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

        // Its file or its mark can be gone, e.g. with the whole folder.
        var now = Json(snapshot);
        if (now == _drafted && (saved.Take(_draftId!) || saved.Exists(_draftId)))
        {
            return;
        }

        _undeleted.RemoveWhere(TryDelete);

        // Else a copy opened again later would go over what the other window saved.
        LeaveNewer(when: null, snapshot);
        try
        {
            var draft = saved.Save(Unnamed(snapshot) with { When = DateTimeOffset.Now, Id = _draftId, IsDraft = true, DraftOf = SavedId });
            (_draftId, _drafted) = (draft.Id, now);
            saved.Take(draft.Id!);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The tester goes on writing, and the next time may work.
        }
    }

    /// <summary>Lets go of the draft: it stays, as one nobody is writing.</summary>
    public void LeaveDraft()
    {
        if (_draftId is not null)
        {
            saved.Release(_draftId);
        }

        (_draftId, _drafted) = (null, null);
    }

    /// <summary>The tester doesn't want it: the draft goes, and nothing is unsaved until the next <see cref="Begin"/>.</summary>
    public void Drop()
    {
        _isDropped = true;
        DeleteDraft();
    }

    // As a box with one line shows it.
    private bool IsCalled(string name) => SavedName?.ReplaceLineEndings(" ").Trim() == name.ReplaceLineEndings(" ").Trim();

    private void Begin(string? savedId, string? name, SavedTest? draft = null, bool keepsDraft = false)
    {
        // Null too for one that isn't there to go on in: another window is writing it, or finished it meanwhile.
        var opened = keepsDraft ? _draftId : draft?.Id is { } id && saved.Take(id) ? id : null;
        if (opened is not null)
        {
            _undeleted.Remove(opened);
        }

        if (opened is null || opened != _draftId)
        {
            DeleteDraft();
            if (_draftId is not null)
            {
                _undeleted.Add(_draftId);
            }
        }

        if (draft is not null && opened is null)
        {
            _shared = savedId ?? _shared;
        }

        (_clean, _isDropped, _draftId, _drafted) = (null, false, opened, opened is null || draft is null ? null : Json(draft));
        (SavedId, SavedName, _nameBefore, _seen) = (savedId, name, null, DateTimeOffset.Now);
        Refresh();
    }

    private void LeaveNewer(DateTimeOffset? when, SavedTest old)
    {
        try
        {
            if (ChangedSince(when) is { } newer && !IsSame(newer, old))
            {
                (SavedId, SavedName, _nameBefore) = (null, null, newer.Name);
            }
        }
        catch (IOException)
        {
            // Nobody knows right now, so it stays the test it was.
        }
    }

    private void DeleteDraft()
    {
        _undeleted.RemoveWhere(TryDelete);
        if (_draftId is not null && TryDelete(_draftId))
        {
            (_draftId, _drafted) = (null, null);
        }
    }

    // False when the file can't be deleted now; it is tried again the next time.
    private bool TryDelete(string id)
    {
        try
        {
            saved.Delete(id);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Only what the tester would miss: a name or a time is no change of the test.
    private static SavedTest Unnamed(SavedTest test) => test with { Name = "", When = default, Id = null, IsDraft = false, DraftOf = null };

    private static string Json(SavedTest test) => JsonSerializer.Serialize(Unnamed(test));

    private static string Json(TaskSheet? sheet) => JsonSerializer.Serialize(sheet);
}
