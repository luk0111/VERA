using Vera.Core;

namespace Vera.Application.Tests;

public sealed class PastTestsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-past-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_saved_test_comes_back_with_its_steps()
    {
        var past = new PastTests(_folder);
        var test = Test("Insert a rectangle", "Word", 9);

        past.Save(test);

        var loaded = past.List().ShouldHaveSingleItem();
        loaded.Steps.ShouldBe(test.Steps);
        (loaded with { Steps = test.Steps }).ShouldBe(test);
        loaded.Commands()!.Select(c => c.ToString()).ShouldBe(["click Insert", "type \"{{secret:pin}}\" into the box"]);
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
    public void Two_tests_in_the_same_second_are_both_kept()
    {
        var past = new PastTests(_folder);
        past.Save(Test("One", "Word", 9));
        past.Save(Test("Two", "Word", 9));

        past.List().Count.ShouldBe(2);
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
    public void Without_a_folder_there_are_no_tests() => new PastTests(_folder).List().ShouldBeEmpty();

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static PastTest Test(string name, string app, int hour) => new(
        name, app, new DateTimeOffset(2026, 12, 16, hour, 0, 0, TimeSpan.Zero), nameof(Verdict.Passed),
        [new PastStep("click Insert", nameof(StepOutcome.Done), "Clicked it", "/runs/01.png"), new PastStep("type \"{{secret:pin}}\" into the box", null, null, null)],
        ProposedByVera: true);
}
