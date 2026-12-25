using Vera.Core;

namespace Vera.Application.Tests;

public sealed class PastTestsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-past-tests", Guid.NewGuid().ToString("N"), "tests");

    [Fact]
    public void A_saved_test_comes_back_with_its_steps()
    {
        var past = new PastTests(_folder);
        var test = Test("Insert a rectangle", "Word", 9);

        past.Save(test);

        var loaded = past.List().ShouldHaveSingleItem();
        loaded.Steps.ShouldBe(test.Steps);
        (loaded with { Steps = test.Steps, File = null }).ShouldBe(test);
        loaded.Commands()!.Select(c => c.ToString()).ShouldBe(["click Insert", "type \"{{secret:pin}}\" into the box"]);
    }

    // The result page reads them in the background. On Windows only a file opened for that can be changed or deleted meanwhile.
    [Fact]
    public void A_test_can_be_changed_and_deleted_while_it_is_read()
    {
        var past = new PastTests(_folder);
        var test = past.Save(Test("One", "Word", 9));

        using (WholeFile.Open(test.File!))
        {
            past.Update(test with { Starred = true });
        }

        past.Find(test.File)!.Starred.ShouldBeTrue();
        using (WholeFile.Open(test.File!))
        {
            past.Delete(test);
        }

        past.List().ShouldBeEmpty();
        Directory.GetFiles(_folder).ShouldBeEmpty();
    }

    [Fact]
    public void Every_run_is_listed_newest_first()
    {
        var past = new PastTests(_folder);
        past.Save(Test("Insert a rectangle", "Word", 8));
        past.Save(Test("Search cats", "Opera", 9));
        past.Save(Test("Insert a rectangle", "Word", 10) with { Verdict = nameof(Verdict.Failed) });
        past.Save(Test("Insert a rectangle", "Pages", 7));

        past.List().Select(t => (t.Name, t.App, t.Verdict)).ShouldBe([
            ("Insert a rectangle", "Word", "Failed"), ("Search cats", "Opera", "Passed"),
            ("Insert a rectangle", "Word", "Passed"), ("Insert a rectangle", "Pages", "Passed")]);
    }

    [Fact]
    public void What_was_said_is_kept_and_older_files_have_none()
    {
        var past = new PastTests(_folder);
        TalkLine[] talk = [new(false, "Insert a rectangle", DateTimeOffset.UnixEpoch), new(true, "1. click Insert", DateTimeOffset.UnixEpoch)];
        past.Save(Test("New", "Word", 10) with { Talk = talk });
        File.WriteAllText(
            Path.Combine(_folder, "old.json"),
            """{"Name":"Old","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","Steps":[{"Text":"click Insert"}],"ProposedByVera":true}""");

        var tests = past.List();

        tests[0].Talk.ShouldBe(talk);
        tests[1].Name.ShouldBe("Old");
        tests[1].Talk.ShouldBeNull();
    }

    [Fact]
    public void A_test_saved_before_sheets_still_opens()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(
            Path.Combine(_folder, "old.json"),
            """{"Name":"Old","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","Steps":[{"Text":"click Insert"}],"ProposedByVera":true}""");

        new PastTests(_folder).List().ShouldHaveSingleItem().Sheet.ShouldBeNull();
    }

    [Fact]
    public void A_test_that_stopped_before_its_last_steps_is_saved_as_unfinished()
    {
        var past = new PastTests(_folder);
        past.Save(Test("New", "Word", 10) with { Unfinished = true });
        File.WriteAllText(
            Path.Combine(_folder, "old.json"),
            """{"Name":"Old","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","Steps":[{"Text":"click Insert"}],"ProposedByVera":true}""");

        past.List().Select(t => (t.Name, t.Unfinished)).ShouldBe([("New", true), ("Old", false)]);
    }

    [Fact]
    public void Parts_are_saved_and_read()
    {
        var past = new PastTests(_folder);
        PastPart[] parts = [new("Page", "Done", "gmail.com"), new("Check", "Waiting", "")];
        past.Save(Test("One", "Word", 9) with { Steps = [new PastStep("click Insert", "Done", null, null, parts), new PastStep("click Delete", null, null, null)] });

        var steps = past.List().ShouldHaveSingleItem().Steps;

        steps[0].Parts.ShouldBe(parts);
        steps[1].Parts.ShouldBeNull();
    }

    [Fact]
    public void What_didnt_go_as_planned_is_saved()
    {
        var past = new PastTests(_folder);
        past.Save(Test("One", "Word", 9) with { Steps = [new PastStep("click Insert", "Done", null, null) { Detour = "VERA used another one." }, new PastStep("click Delete", "Done", null, null)] });

        past.List().ShouldHaveSingleItem().Steps.Select(s => s.Detour).ShouldBe(["VERA used another one.", null]);
    }

    // Run again, the test goes the way that worked.
    [Fact]
    public void A_step_another_way_took_the_place_of_isnt_run_again()
    {
        var past = new PastTests(_folder);
        past.Save(Test("One", "Word", 9) with { Steps = [new PastStep("click Insert", "Done", null, null), new PastStep("click Shapes", "NotDone", null, null) { Replaced = true }, new PastStep("press f3", "Done", null, null)] });

        past.List().ShouldHaveSingleItem().Commands()!.Select(c => c.ToString()).ShouldBe(["click Insert", "press f3"]);
    }

    [Fact]
    public void A_test_from_before_parts_still_opens()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(
            Path.Combine(_folder, "old.json"),
            """{"Name":"Old","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","Steps":[{"Text":"click Insert","Outcome":"Done"}],"ProposedByVera":true}""");

        var step = new PastTests(_folder).List().ShouldHaveSingleItem().Steps.ShouldHaveSingleItem();
        (step.Parts, step.Detour).ShouldBe((null, null));
    }

    [Fact]
    public void A_part_from_another_version_doesnt_lose_the_test()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(
            Path.Combine(_folder, "test.json"),
            """
            {"Name":"One","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","ProposedByVera":true,"Steps":[{"Text":"click Insert","Parts":[
                {"Kind":"Smell","State":"Faint","Text":"roses"},
                {"Kind":"Page","State":"Done","Text":null},
                {"State":"Done","Text":"no kind"},
                {"Kind":"Page","Text":"no state"},
                null]}]}
            """);

        var step = new PastTests(_folder).List().ShouldHaveSingleItem().Steps.ShouldHaveSingleItem();

        step.Parts.ShouldBe([new PastPart("Smell", "Faint", "roses")]);
    }

    [Fact]
    public void A_sheet_is_saved_with_the_test()
    {
        var past = new PastTests(_folder);
        var sheet = new TaskSheet("g", "Word is open", [new PassCondition("Inserted", ["expect the rectangle"])], ["A blank page"], "Which one?");

        past.Save(Test("One", "Word", 9) with { Sheet = sheet });

        var loaded = past.List().ShouldHaveSingleItem().Sheet.ShouldNotBeNull();
        (loaded.Goal, loaded.StartsFrom, loaded.Question).ShouldBe(("g", "Word is open", "Which one?"));
        loaded.Assumed.ShouldBe(["A blank page"]);
        var condition = loaded.PassesWhen.ShouldHaveSingleItem();
        condition.Text.ShouldBe("Inserted");
        condition.Checks.ShouldBe(["expect the rectangle"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("5")]
    [InlineData("\"a sheet\"")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"Goal":5,"PassesWhen":[],"Assumed":[]}""")]
    [InlineData("""{"Goal":"g","Assumed":[]}""")]
    [InlineData("""{"Goal":"g","PassesWhen":[]}""")]
    [InlineData("""{"Goal":"g","PassesWhen":[null],"Assumed":[]}""")]
    [InlineData("""{"Goal":"g","PassesWhen":[{"Checks":[]}],"Assumed":[]}""")]
    [InlineData("""{"Goal":"g","PassesWhen":[{"Text":"t"}],"Assumed":[]}""")]
    [InlineData("""{"Goal":"g","PassesWhen":[{"Text":"t","Checks":[null]}],"Assumed":[]}""")]
    [InlineData("""{"Goal":"g","PassesWhen":[],"Assumed":[null]}""")]
    [InlineData("""{"Goal":"\ud800","PassesWhen":[],"Assumed":[]}""")]
    public void A_broken_sheet_doesnt_hide_its_test(string sheet)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(
            Path.Combine(_folder, "test.json"),
            $$"""{"Name":"One","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","Steps":[{"Text":"click Insert"}],"ProposedByVera":true,"Sheet":{{sheet}}}""");

        new PastTests(_folder).List().ShouldHaveSingleItem().Sheet.ShouldBeNull();
    }

    [Fact]
    public void A_deleted_test_takes_its_pictures_with_it_and_nothing_else()
    {
        var past = new PastTests(_folder);
        var (first, second, record) = (Put("steps", "1", "01.png"), Put("steps", "1", "02.png"), Put("steps", "1", "run.json"));
        var other = Put("steps", "2", "01.png");
        past.Save(Test("One", "Word", 9) with { Steps = [new PastStep("click Insert", "Done", null, first)] });
        past.Save(Test("Two", "Word", 10) with { Steps = [new PastStep("click Insert", "Done", null, other)] });

        past.Delete(past.List()[1]);

        past.List().ShouldHaveSingleItem().Name.ShouldBe("Two");
        new[] { first, second, record }.ShouldAllBe(f => !File.Exists(f));
        Directory.Exists(Path.GetDirectoryName(first)).ShouldBeFalse();
        File.Exists(other).ShouldBeTrue();
    }

    [Fact]
    public void Files_that_arent_a_runs_own_are_never_deleted()
    {
        var past = new PastTests(_folder);
        string[] mine = [Put("holiday", "01.png"), Put("steps", "01.png"), Put("steps", "1", "deeper", "01.png"), Put("steps", "1", "notes.txt")];
        var picture = Put("steps", "1", "01.png");
        past.Save(Test("One", "Word", 9) with { Steps = [.. mine.Append(picture).Select(f => new PastStep("click Insert", "Done", null, f))] });

        past.Delete(past.List()[0]);

        past.List().ShouldBeEmpty();
        File.Exists(picture).ShouldBeFalse();
        mine.ShouldAllBe(f => File.Exists(f));
    }

    [Fact]
    public void Two_tests_in_the_same_second_are_both_kept()
    {
        var past = new PastTests(_folder);
        past.Save(Test("One", "Word", 9));
        past.Save(Test("Two", "Word", 9));

        past.List().Count.ShouldBe(2);
    }

    [Fact]
    public async Task Many_at_once_in_the_same_second_are_all_kept()
    {
        var past = new PastTests(_folder);

        var files = await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() => past.Save(Test($"{i}", "Word", 9)).File!)));

        files.Distinct().Count().ShouldBe(64);
        past.List().Count.ShouldBe(64);
        Directory.GetFiles(_folder).ShouldAllBe(f => f.EndsWith(".json", StringComparison.Ordinal));
    }

    // A file written in place would change under the reader, and be half a file if the writing stopped.
    [Fact]
    public void Update_never_writes_into_the_old_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows doesn't replace a file that is open this way.");
        var past = new PastTests(_folder);
        var saved = past.Save(Test("One", "Word", 9));
        var before = File.ReadAllText(saved.File!);
        using var old = new StreamReader(new FileStream(saved.File!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));

        past.Update(saved with { Title = "Two" });

        old.ReadToEnd().ShouldBe(before);
    }

    [Fact]
    public void A_file_that_cant_be_read_is_skipped()
    {
        var past = new PastTests(_folder);
        past.Save(Test("One", "Word", 9));
        File.WriteAllText(Path.Combine(_folder, "broken.json"), "{ nope");
        File.WriteAllText(Path.Combine(_folder, "empty.json"), "{}");

        past.List().ShouldHaveSingleItem();
    }

    [Fact]
    public void Steps_VERA_no_longer_knows_give_no_commands() =>
        (Test("One", "Word", 9) with { Steps = [new PastStep("dance", null, null, null)] }).Commands().ShouldBeNull();

    [Fact]
    public void Title_star_and_saved_test_are_kept()
    {
        var past = new PastTests(_folder);
        past.Save(Test("One", "Word", 9) with { Title = "Shapes", Starred = true, SavedId = "20261216-080000" });

        var loaded = past.List().ShouldHaveSingleItem();

        (loaded.Title, loaded.Starred, loaded.SavedId, loaded.Shown).ShouldBe(("Shapes", true, "20261216-080000", "Shapes"));
    }

    [Fact]
    public void A_test_from_before_has_no_title()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(
            Path.Combine(_folder, "old.json"),
            """{"Name":"Old","App":"Word","When":"2026-12-01T09:00:00+00:00","Verdict":"Passed","Steps":[{"Text":"click Insert"}],"ProposedByVera":true}""");

        var test = new PastTests(_folder).List().ShouldHaveSingleItem();

        (test.Title, test.Starred, test.SavedId, test.Shown).ShouldBe((null, false, null, "Old"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void A_blank_title_shows_the_name(string? title) => (Test("One", "Word", 9) with { Title = title }).Shown.ShouldBe("One");

    [Fact]
    public void Save_returns_where_it_is()
    {
        var past = new PastTests(_folder);

        var saved = past.Save(Test("One", "Word", 9));

        saved.File.ShouldBe(past.List().ShouldHaveSingleItem().File);
        saved.File.ShouldNotBeNull();
    }

    [Fact]
    public void Update_changes_the_same_file()
    {
        var past = new PastTests(_folder);
        var saved = past.Save(Test("One", "Word", 9));

        var updated = past.Update(saved with { Title = "Two" });

        updated.File.ShouldBe(saved.File);
        past.List().ShouldHaveSingleItem().Title.ShouldBe("Two");
        Directory.GetFiles(_folder).ShouldBe([saved.File!]);
    }

    [Fact]
    public void Find_reads_the_file_as_it_is_now()
    {
        var past = new PastTests(_folder);
        var saved = past.Save(Test("One", "Word", 9));
        past.Update(saved with { Title = "Two", Starred = true });

        var now = past.Find(saved.File).ShouldNotBeNull();

        (now.Title, now.Starred, now.File).ShouldBe(("Two", true, saved.File));
        past.Delete(now);
        past.Find(saved.File).ShouldBeNull();
        past.Find(null).ShouldBeNull();
    }

    [Fact]
    public void Update_doesnt_bring_back_a_deleted_test()
    {
        var past = new PastTests(_folder);
        var saved = past.Save(Test("One", "Word", 9));
        past.Delete(saved);

        Should.Throw<FileNotFoundException>(() => past.Update(saved with { Title = "Two" }));

        Directory.GetFiles(_folder).ShouldBeEmpty();
    }

    [Fact]
    public void A_test_that_was_never_saved_cant_be_updated() =>
        Should.Throw<ArgumentException>(() => new PastTests(_folder).Update(Test("One", "Word", 9)));

    [Fact]
    public void Without_a_folder_there_are_no_tests() => new PastTests(_folder).List().ShouldBeEmpty();

    public void Dispose()
    {
        if (Directory.Exists(Runs))
        {
            Directory.Delete(Runs, recursive: true);
        }
    }

    private string Runs => Path.GetDirectoryName(_folder)!;

    private string Put(params string[] path)
    {
        var file = Path.Combine([Runs, .. path]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "made up");
        return file;
    }

    private static PastTest Test(string name, string app, int hour) => new(
        name, app, new DateTimeOffset(2026, 12, 16, hour, 0, 0, TimeSpan.Zero), nameof(Verdict.Passed),
        [new PastStep("click Insert", nameof(StepOutcome.Done), "Clicked it", "/runs/01.png"), new PastStep("type \"{{secret:pin}}\" into the box", null, null, null)],
        ProposedByVera: true);
}
