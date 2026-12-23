using Vera.Application;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>What of the test being made is saved, and its draft.</summary>
public sealed class TestKeeperTests : IDisposable
{
    private static readonly DateTimeOffset Earlier = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeVera _vera = new();
    private readonly TestKeeper _keeper;

    public TestKeeperTests() => _keeper = new TestKeeper(_vera.Saved);

    private string Folder => Path.Combine(_vera.FolderPath, "saved");

    public void Dispose() => _vera.Dispose();

    [Fact]
    public void A_new_test_is_unsaved_as_soon_as_there_is_something()
    {
        _keeper.Begin();

        _keeper.IsUnsaved(null).ShouldBeFalse();
        _keeper.IsUnsaved(Test("Insert a rectangle")).ShouldBeTrue();
    }

    [Fact]
    public void Only_what_changed_since_is_unsaved()
    {
        _keeper.Clean(Test("one", "click Insert"));

        // Another list with the same steps, another name and another time change nothing about the test.
        _keeper.IsUnsaved(Test("one", "click Insert") with { Name = "x", When = Earlier, Id = "y", IsDraft = true, DraftOf = "z" }).ShouldBeFalse();
        _keeper.IsUnsaved(Test("two", "click Insert")).ShouldBeTrue();
        _keeper.IsUnsaved(Test("one", "click File")).ShouldBeTrue();
        _keeper.IsUnsaved(Test("one", "click Insert")).ShouldBeFalse();
    }

    [Fact]
    public void Saved_twice_it_is_one_file()
    {
        var first = _keeper.Save(Test("one"), "Rectangle");
        (_keeper.SavedId, _keeper.SavedName).ShouldBe((first.Id, "Rectangle"));
        first.When.ShouldBeGreaterThan(DateTimeOffset.Now.AddMinutes(-1));
        _keeper.IsUnsaved(Test("one")).ShouldBeFalse();
        _keeper.IsUnsaved(Test("two")).ShouldBeTrue();

        _keeper.Save(Test("two"), "Rectangle").Id.ShouldBe(first.Id);

        var kept = _vera.Saved.List().ShouldHaveSingleItem();
        (kept.Name, kept.What, kept.IsDraft).ShouldBe(("Rectangle", "two", false));
    }

    [Fact]
    public void A_new_test_doesnt_go_over_the_one_before()
    {
        _keeper.Save(Test("one"), "One");

        _keeper.Begin();

        (_keeper.SavedId, _keeper.SavedName).ShouldBe((null, null));
        _keeper.IsUnsaved(Test("one")).ShouldBeTrue();
        _keeper.Save(Test("two"), "Two");
        _vera.Saved.List().Select(t => t.Name).ShouldBe(["One", "Two"], ignoreOrder: true);
    }

    [Fact]
    public void The_draft_is_one_file_written_only_when_something_changed()
    {
        _keeper.KeepDraft(Test("one"));
        var draft = _vera.Saved.List().ShouldHaveSingleItem();
        (draft.IsDraft, draft.What, draft.Name, draft.DraftOf).ShouldBe((true, "one", "", null));

        _keeper.KeepDraft(Test("two"));
        var changed = _vera.Saved.List().ShouldHaveSingleItem();
        (changed.Id, changed.What).ShouldBe((draft.Id, "two"));

        // Not written again: it would be back.
        _vera.Saved.Delete(draft.Id!);
        _keeper.KeepDraft(Test("two"));
        _vera.Saved.List().ShouldBeEmpty();
    }

    [Fact]
    public void The_draft_goes_when_nothing_is_unsaved_any_more()
    {
        _keeper.Clean(Test("one"));
        _keeper.KeepDraft(Test("one"));
        _vera.Saved.List().ShouldBeEmpty();

        _keeper.KeepDraft(Test("two"));
        _vera.Saved.List().ShouldHaveSingleItem();
        _keeper.KeepDraft(Test("one"));
        _vera.Saved.List().ShouldBeEmpty();

        // The same words again are a new draft.
        _keeper.KeepDraft(Test("two"));
        _vera.Saved.List().ShouldHaveSingleItem();
        _keeper.KeepDraft(null);
        _vera.Saved.List().ShouldBeEmpty();
    }

    [Fact]
    public void Saving_takes_the_draft_away()
    {
        _keeper.KeepDraft(Test("one"));

        var saved = _keeper.Save(Test("one"), "Rectangle");
        _keeper.KeepDraft(Test("one"));

        _vera.Saved.List().ShouldHaveSingleItem().Id.ShouldBe(saved.Id);
        _keeper.KeepDraft(Test("two"));
        _vera.Saved.List().Single(t => t.IsDraft).DraftOf.ShouldBe(saved.Id);
    }

    [Fact]
    public void A_dropped_test_isnt_there_until_another_one_begins()
    {
        _keeper.KeepDraft(Test("one"));

        _keeper.Drop();
        _keeper.KeepDraft(Test("one"));

        _vera.Saved.List().ShouldBeEmpty();
        _keeper.IsUnsaved(Test("one")).ShouldBeFalse();
        _keeper.Begin();
        _keeper.IsUnsaved(Test("one")).ShouldBeTrue();
    }

    [Fact]
    public void An_opened_draft_goes_on_in_its_file()
    {
        var saved = _vera.Saved.Save(Test("one") with { Name = "Rectangle", When = Earlier });
        var draft = _vera.Saved.Save(Test("two") with { When = Earlier.AddDays(1), IsDraft = true, DraftOf = saved.Id });

        _keeper.Begin(draft);

        (_keeper.SavedId, _keeper.SavedName).ShouldBe((saved.Id, "Rectangle"));
        _keeper.IsUnsaved(Test("two")).ShouldBeTrue();
        _keeper.KeepDraft(Test("two"));
        _vera.Saved.Find(draft.Id!)!.When.ShouldBe(draft.When);
        _keeper.KeepDraft(Test("three"));
        _vera.Saved.Find(draft.Id!)!.What.ShouldBe("three");
        _keeper.Save(Test("three"), "Rectangle");
        var kept = _vera.Saved.List().ShouldHaveSingleItem();
        (kept.Id, kept.What).ShouldBe((saved.Id, "three"));
    }

    [Fact]
    public void A_saved_test_renamed_or_deleted_meanwhile_is_noticed()
    {
        var saved = _vera.Saved.Save(Test("one") with { Name = "Rectangle", When = Earlier });
        _keeper.Begin(saved);

        _vera.Saved.Save(saved with { Name = "Red rectangle" });
        _keeper.Refresh();
        (_keeper.SavedId, _keeper.SavedName).ShouldBe((saved.Id, "Red rectangle"));

        _vera.Saved.Delete(saved.Id!);
        _keeper.Refresh();
        (_keeper.SavedId, _keeper.SavedName).ShouldBe((null, null));
    }

    // Nobody begins another one without having asked about the one before.
    [Fact]
    public void The_draft_of_the_test_before_goes_when_another_begins()
    {
        _keeper.KeepDraft(Test("one"));

        _keeper.Begin();

        _vera.Saved.List().ShouldBeEmpty();
        _keeper.KeepDraft(Test("one"));
        _vera.Saved.List().ShouldHaveSingleItem();
    }

    [Fact]
    public void A_draft_opened_again_stays()
    {
        _keeper.KeepDraft(Test("one"));
        var draft = _vera.Saved.List().ShouldHaveSingleItem();

        _keeper.Begin(draft);

        _vera.Saved.List().ShouldHaveSingleItem().Id.ShouldBe(draft.Id);
    }

    // Else it would be offered at the next start, though the tester chose not to keep it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_draft_that_cant_be_deleted_goes_the_next_time(bool written)
    {
        _keeper.KeepDraft(Test("one"));
        var stuck = _vera.Saved.List().ShouldHaveSingleItem().Id!;
        using (Hold(stuck))
        {
            _keeper.Drop();
            _keeper.Begin();
            _keeper.Begin();
            _vera.Saved.Exists(stuck).ShouldBeTrue();
        }

        // The next test has a keeper of its own.
        _keeper.Next().KeepDraft(written ? Test("two") : null);

        _vera.Saved.List().Select(t => t.What).ShouldBe(written ? ["two"] : []);
    }

    // It is the test being made again.
    [Fact]
    public void A_draft_that_couldnt_be_deleted_stays_when_it_is_opened()
    {
        _keeper.KeepDraft(Test("one"));
        var draft = _vera.Saved.List().ShouldHaveSingleItem();
        using (Hold(draft.Id!))
        {
            _keeper.Begin();
        }

        _keeper.Begin(draft);
        _keeper.KeepDraft(Test("one"));

        _vera.Saved.List().ShouldHaveSingleItem().Id.ShouldBe(draft.Id);
    }

    // A virus scanner can hold it.
    [Fact]
    public void A_saved_test_that_cant_be_read_isnt_forgotten()
    {
        var saved = _vera.Saved.Save(Test("one") with { Name = "Rectangle", When = Earlier });
        _keeper.Begin(saved);

        using (new FileStream(Path.Combine(Folder, saved.Id + ".json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            _vera.Saved.Find(saved.Id).ShouldBeNull();
            _keeper.Refresh();
            (_keeper.SavedId, _keeper.SavedName).ShouldBe((saved.Id, "Rectangle"));
            _keeper.Begin(saved);
            (_keeper.SavedId, _keeper.SavedName).ShouldBe((saved.Id, "Rectangle"));
        }
    }

    // Only the steps page knows what was left out, and only of the sheet it was left out of.
    [Theory]
    [InlineData("the same", new[] { "It is red" })]
    [InlineData("another", new string[0])]
    public void What_was_left_out_stays_with_its_sheet(string goal, string[] leftOut)
    {
        static TaskSheet Sheet(string goal) => new(goal, null, [new PassCondition("It is shown", [])], []);
        _keeper.Save(Test("one") with { Sheet = Sheet("the same"), LeftOut = ["It is red"] }, "Rectangle");

        var now = Test("one", "click Insert") with { Sheet = Sheet(goal) };
        _keeper.Save(now, "Rectangle").LeftOut.ShouldBe(leftOut);

        _vera.Saved.List().ShouldHaveSingleItem().LeftOut.ShouldBe(leftOut);
        _keeper.IsUnsaved(now).ShouldBeFalse();
    }

    [Fact]
    public void Where_nothing_can_be_written_only_Save_says_so()
    {
        Directory.CreateDirectory(_vera.FolderPath);
        File.WriteAllText(Folder, "");

        _keeper.KeepDraft(Test("one"));
        Should.Throw<IOException>(() => _keeper.Save(Test("one"), "Rectangle"));

        _keeper.SavedId.ShouldBeNull();
        _keeper.IsUnsaved(Test("one")).ShouldBeTrue();

        // As soon as it can be written, the same words are.
        File.Delete(Folder);
        _keeper.KeepDraft(Test("one"));
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeTrue();
    }

    /// <summary>The file can be read but not deleted until the result is disposed.</summary>
    private Holding Hold(string id)
    {
        var holding = new Holding(Folder, id);
        Assert.SkipUnless(holding.Holds, "This user may delete any file, e.g. root in a container.");
        return holding;
    }

    private static SavedTest Test(string what, params string[] steps) => new("", "Word", default, what) { Steps = [.. steps] };

    private sealed class Holding : IDisposable
    {
        private readonly string _folder;
        private readonly FileStream? _open;

        public Holding(string folder, string id)
        {
            _folder = folder;
            if (OperatingSystem.IsWindows())
            {
                _open = new FileStream(Path.Combine(folder, id + ".json"), FileMode.Open, FileAccess.Read, FileShare.Read);
                Holds = true;
                return;
            }

            // There a file that is open can be deleted, but not from a folder that can't be written to.
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            Holds = !CanWrite();
            if (!Holds)
            {
                Dispose();
            }
        }

        public bool Holds { get; }

        public void Dispose()
        {
            _open?.Dispose();
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        private bool CanWrite()
        {
            try
            {
                var file = Path.Combine(_folder, "probe");
                File.WriteAllText(file, "");
                File.Delete(file);
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
