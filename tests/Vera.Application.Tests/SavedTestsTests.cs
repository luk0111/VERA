namespace Vera.Application.Tests;

public sealed class SavedTestsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vera-saved-tests", Guid.NewGuid().ToString("N"));

    private string Folder => Path.Combine(_root, "saved");

    [Fact]
    public void What_is_saved_comes_back_as_it_was()
    {
        var saved = new SavedTests(Folder);
        var test = new SavedTest("Shapes", "Word", At(9), "Insert a rectangle")
        {
            Asked = ["Insert a shape", "A rectangle"],
            Steps = ["click Insert", "clik nothing", "expect the rectangle"],
            LookAgain = true,
            ProposedByVera = true,
            Sheet = new TaskSheet("g", "Word is open", [new PassCondition("Inserted", ["expect the rectangle"])], ["A blank page"], "Which one?")
            {
                Site = "example.com",
                Way = "By the menu",
            },
            Note = "A note",
            LeftOut = ["dance"],
            Talk = [new TalkLine(false, "Insert a rectangle", At(8)), new TalkLine(true, "1. click Insert", At(9))],
            IsDraft = true,
            DraftOf = "20261216-080000",
        };

        var id = saved.Save(test).Id.ShouldNotBeNull();

        var loaded = saved.Find(id).ShouldNotBeNull();
        loaded.Id.ShouldBe(id);
        (loaded.Name, loaded.App, loaded.When, loaded.What).ShouldBe(("Shapes", "Word", At(9), "Insert a rectangle"));
        loaded.Asked.ShouldBe(test.Asked);
        loaded.Steps.ShouldBe(test.Steps);
        (loaded.LookAgain, loaded.ProposedByVera, loaded.IsDraft).ShouldBe((true, true, true));
        (loaded.Note, loaded.DraftOf).ShouldBe(("A note", "20261216-080000"));
        loaded.LeftOut.ShouldBe(test.LeftOut);
        loaded.Talk.ShouldBe(test.Talk);
        var sheet = loaded.Sheet.ShouldNotBeNull();
        (sheet.Goal, sheet.StartsFrom, sheet.Question, sheet.Site, sheet.Way).ShouldBe(("g", "Word is open", "Which one?", "example.com", "By the menu"));
        sheet.Assumed.ShouldBe(["A blank page"]);
        var condition = sheet.PassesWhen.ShouldHaveSingleItem();
        condition.Text.ShouldBe("Inserted");
        condition.Checks.ShouldBe(["expect the rectangle"]);
        loaded.Commands().ShouldBeNull();
    }

    [Fact]
    public void Saving_again_writes_over_the_same_file()
    {
        var saved = new SavedTests(Folder);
        var first = saved.Save(Test("One", 9));

        var second = saved.Save(first with { Name = "Two" });

        second.Id.ShouldBe(first.Id);
        saved.List().ShouldHaveSingleItem().Name.ShouldBe("Two");
        Directory.GetFiles(Folder).ShouldHaveSingleItem().ShouldEndWith(first.Id + ".json");
    }

    [Fact]
    public void Two_saved_in_the_same_second_are_two()
    {
        var saved = new SavedTests(Folder);

        var first = saved.Save(Test("One", 9));
        var second = saved.Save(Test("Two", 9));

        second.Id.ShouldNotBe(first.Id);
        saved.List().Count.ShouldBe(2);
    }

    // Another window or the terminal app uses the same folder.
    [Fact]
    public async Task Many_saved_at_once_in_the_same_second_are_all_kept()
    {
        var saved = new SavedTests(Folder);

        var ids = await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() => saved.Save(Test($"{i}", 9)).Id!)));

        ids.Distinct().Count().ShouldBe(64);
        saved.List().Select(t => t.Name).Order().ShouldBe(Enumerable.Range(0, 64).Select(i => $"{i}").Order());
        Directory.GetFiles(Folder).ShouldAllBe(f => f.EndsWith(".json", StringComparison.Ordinal));
    }

    // A file written in place would change under the reader, and be half a file if the writing stopped.
    [Fact]
    public void Saving_again_never_writes_into_the_old_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows doesn't move over a file that is open.");
        var saved = new SavedTests(Folder);
        var first = saved.Save(Test("One", 9));
        var path = Path.Combine(Folder, first.Id + ".json");
        var before = File.ReadAllText(path);
        using var old = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

        saved.Save(first with { Name = "Two" });

        old.ReadToEnd().ShouldBe(before);
    }

    [Fact]
    public void A_save_that_fails_leaves_nothing_behind()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "taken.json"));

        var error = Should.Throw<Exception>(() => new SavedTests(Folder).Save(Test("One", 9) with { Id = "taken" }));

        (error is IOException or UnauthorizedAccessException).ShouldBeTrue(error.ToString());
        Directory.GetFiles(Folder).ShouldBeEmpty();
    }

    // Two windows of VERA use the same folder.
    [Fact]
    public void A_draft_is_only_one_windows_until_that_one_ends()
    {
        using var first = new SavedTests(Folder);
        using var second = new SavedTests(Folder);
        var id = first.Save(Test("", 9) with { IsDraft = true }).Id!;

        first.Take(id).ShouldBeTrue();
        first.Take(id).ShouldBeTrue();
        second.Take(id).ShouldBeFalse();
        second.List().ShouldHaveSingleItem().Id.ShouldBe(id);

        first.Dispose();
        second.Take(id).ShouldBeTrue();
        second.Delete(id);
        second.Take(id).ShouldBeFalse();
        Directory.GetFiles(Folder).ShouldBeEmpty();
    }

    // The mark is still there after a power cut, and belongs to nobody.
    [Fact]
    public void A_draft_of_a_VERA_that_crashed_can_be_taken()
    {
        using var saved = new SavedTests(Folder);
        var id = saved.Save(Test("", 9) with { IsDraft = true }).Id!;
        File.WriteAllText(Path.Combine(Folder, id + ".json.open"), "");

        saved.Take(id).ShouldBeTrue();
        saved.Delete(id);

        Directory.GetFiles(Folder).ShouldBeEmpty();
    }

    // The front page looks at every draft: one it took would be gone from the other window.
    [Fact]
    public void Another_window_can_tell_a_draft_is_taken_without_taking_it()
    {
        using var first = new SavedTests(Folder);
        using var second = new SavedTests(Folder);
        var id = first.Save(Test("", 9) with { IsDraft = true }).Id!;
        first.IsTakenElsewhere(id).ShouldBeFalse();
        second.IsTakenElsewhere(id).ShouldBeFalse();
        Directory.GetFiles(Folder).ShouldHaveSingleItem();

        first.Take(id).ShouldBeTrue();
        second.IsTakenElsewhere(id).ShouldBeTrue();
        first.IsTakenElsewhere(id).ShouldBeFalse();

        first.Release(id);
        second.IsTakenElsewhere(id).ShouldBeFalse();
        second.Take(id).ShouldBeTrue();
        first.IsTakenElsewhere(id).ShouldBeTrue();
        first.List().ShouldHaveSingleItem().Id.ShouldBe(id);
    }

    [Fact]
    public void A_draft_of_a_VERA_that_crashed_isnt_taken()
    {
        using var saved = new SavedTests(Folder);
        var id = saved.Save(Test("", 9) with { IsDraft = true }).Id!;
        File.WriteAllText(Path.Combine(Folder, id + ".json.open"), "");

        saved.IsTakenElsewhere(id).ShouldBeFalse();
        saved.IsTakenElsewhere("gone").ShouldBeFalse();
        saved.IsTakenElsewhere("../x").ShouldBeFalse();
    }

    // Else another window could take a draft that this one goes on writing.
    [Fact]
    public void A_draft_whose_mark_is_gone_is_taken_again()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows doesn't delete a file that is open.");
        using var first = new SavedTests(Folder);
        using var second = new SavedTests(Folder);
        var draft = first.Save(Test("", 9) with { IsDraft = true });
        first.Take(draft.Id!).ShouldBeTrue();
        Directory.Delete(Folder, recursive: true);
        first.Take(draft.Id!).ShouldBeFalse();

        first.Save(draft);
        first.Take(draft.Id!).ShouldBeTrue();

        second.Take(draft.Id!).ShouldBeFalse();
    }

    [Fact]
    public void A_folder_that_cant_be_read_has_no_tests()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Needs the rights of a Mac or Linux folder.");
            return;
        }

        var saved = new SavedTests(Folder);
        saved.Save(Test("One", 9));
        File.SetUnixFileMode(Folder, UnixFileMode.None);
        try
        {
            Assert.SkipWhen(CanList(), "This user may read any folder, e.g. root in a container.");

            saved.List().ShouldBeEmpty();
        }
        finally
        {
            File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        bool CanList()
        {
            try
            {
                return Directory.GetFiles(Folder).Length > 0;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    [Fact]
    public void Newest_first_and_a_broken_file_is_skipped()
    {
        var saved = new SavedTests(Folder);
        saved.Save(Test("Eight", 8));
        saved.Save(Test("Ten", 10));
        saved.Save(Test("Nine", 9));
        File.WriteAllText(Path.Combine(Folder, "broken.json"), "{");
        File.WriteAllText(Path.Combine(Folder, "empty.json"), "null");
        File.WriteAllText(Path.Combine(Folder, "other.json"), """{"Name":"x"}""");

        saved.List().Select(t => t.Name).ShouldBe(["Ten", "Nine", "Eight"]);
    }

    [Theory]
    [InlineData("\"Asked\":null")]
    [InlineData("\"Asked\":[null]")]
    [InlineData("\"Steps\":null")]
    [InlineData("\"Steps\":[null]")]
    [InlineData("\"LeftOut\":null")]
    [InlineData("\"LeftOut\":[null]")]
    [InlineData("\"Talk\":[null]")]
    [InlineData("\"Talk\":[{\"ByVera\":true}]")]
    [InlineData("\"What\":null")]
    public void A_file_with_something_missing_is_skipped(string property)
    {
        Put(Path.Combine(Folder, "test.json"), $$"""{"Name":"One","App":"Word","What":"w",{{property}}}""");

        new SavedTests(Folder).List().ShouldBeEmpty();
        new SavedTests(Folder).Find("test").ShouldBeNull();
    }

    [Fact]
    public void A_file_without_the_newer_properties_still_opens()
    {
        Put(Path.Combine(Folder, "old.json"), """{"Name":"Old","App":"Word","When":"2026-12-01T09:00:00+00:00","What":"w"}""");

        var test = new SavedTests(Folder).List().ShouldHaveSingleItem();

        (test.Id, test.Sheet, test.Talk).ShouldBe(("old", null, null));
        test.Asked.Concat(test.Steps).Concat(test.LeftOut).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData("C:x")]
    public void An_id_is_only_a_name_in_the_folder(string id)
    {
        Directory.CreateDirectory(Folder);
        var outside = Path.Combine(Folder, id + ".json");

        // Windows reads C: as a drive, so such a file can't be put in the folder there.
        var put = !(OperatingSystem.IsWindows() && id.Contains(':', StringComparison.Ordinal));
        if (put)
        {
            Put(outside, """{"Name":"x","App":"Word","What":"w"}""");
        }

        var saved = new SavedTests(Folder);

        saved.Find(id).ShouldBeNull();
        saved.Exists(id).ShouldBeFalse();
        saved.Delete(id);
        File.Exists(outside).ShouldBe(put);
    }

    [Fact]
    public void A_deleted_one_is_gone_and_deleting_it_twice_is_fine()
    {
        var saved = new SavedTests(Folder);
        var id = saved.Save(Test("One", 9)).Id!;

        saved.Delete(id);
        saved.Delete(id);

        saved.Find(id).ShouldBeNull();
        saved.List().ShouldBeEmpty();
    }

    // One another program holds open can't be read either.
    [Fact]
    public void One_that_cant_be_read_is_still_there()
    {
        Put(Path.Combine(Folder, "broken.json"), "{");
        var saved = new SavedTests(Folder);

        saved.Find("broken").ShouldBeNull();
        saved.Exists("broken").ShouldBeTrue();
        saved.Delete("broken");
        saved.Exists("broken").ShouldBeFalse();
        saved.Exists(null).ShouldBeFalse();
    }

    // A draft of it compares the time to know whether the test was changed since.
    [Fact]
    public void A_new_name_changes_nothing_else()
    {
        var saved = new SavedTests(Folder);
        var when = DateTimeOffset.Now;
        var test = saved.Save(Test("One", 9) with { When = when, Steps = ["click Insert"], Note = "A note" });

        saved.Rename(test.Id!, "Two");

        var now = saved.List().ShouldHaveSingleItem();
        (now.Id, now.Name, now.When, now.What, now.Note).ShouldBe((test.Id, "Two", when, "Insert a rectangle", "A note"));
        now.Steps.ShouldBe(["click Insert"]);
    }

    [Fact]
    public void A_new_name_never_brings_a_deleted_one_back()
    {
        var saved = new SavedTests(Folder);
        var test = saved.Save(Test("One", 9));
        saved.Delete(test.Id!);

        Should.Throw<FileNotFoundException>(() => saved.Rename(test.Id!, "Two"));

        saved.List().ShouldBeEmpty();
    }

    [Fact]
    public void One_that_cant_be_read_right_now_isnt_said_to_be_deleted()
    {
        var saved = new SavedTests(Folder);
        var test = saved.Save(Test("One", 9));
        Put(Path.Combine(Folder, test.Id + ".json"), "{");

        Should.Throw<IOException>(() => saved.Rename(test.Id!, "Two")).ShouldNotBeOfType<FileNotFoundException>();

        File.ReadAllText(Path.Combine(Folder, test.Id + ".json")).ShouldBe("{");
    }

    [Fact]
    public void Without_a_folder_there_is_nothing_to_find_or_delete()
    {
        var saved = new SavedTests(Folder);

        saved.Delete("gone");

        saved.Find("gone").ShouldBeNull();
        saved.List().ShouldBeEmpty();
    }

    [Fact]
    public void Commands_reads_the_steps()
    {
        (Test("One", 9) with { Steps = ["click Insert", "expect the rectangle"] }).Commands()!.Select(c => c.ToString())
            .ShouldBe(["click Insert", "expect the rectangle"]);
        Test("One", 9).Commands().ShouldBeNull();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static DateTimeOffset At(int hour) => new(2026, 12, 16, hour, 0, 0, TimeSpan.Zero);

    private static SavedTest Test(string name, int hour) => new(name, "Word", At(hour), "Insert a rectangle");

    private static void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
