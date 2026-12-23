using Vera.Application;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>The page with the past tests: what it finds, filters, stars, renames and deletes.</summary>
public sealed class PastPageTests : IDisposable
{
    private const string Gone = "That test was deleted meanwhile.";

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public PastPageTests() => _app = _vera.NewApp();

    private static DateTimeOffset Yesterday => DateTimeOffset.Now.AddDays(-1);

    private string PastFolder => Path.Combine(_vera.FolderPath, "tests");

    public void Dispose() => _vera.Dispose();

    [Theory]
    [InlineData("masina", true)] // The name the tester gave.
    [InlineData("tarii", true)] // The task.
    [InlineData("opera", true)]
    [InlineData("word", false)]
    [InlineData("  ", true)]
    public async Task Search_looks_in_the_name_the_task_and_the_app(string search, bool isFound)
    {
        Ran("Harta Țării", app: "opera.exe", title: "Mașină roșie");
        var page = await OpenAsync();

        page.Search = search;

        page.Past.Count.ShouldBe(isFound ? 1 : 0);
    }

    [Fact]
    public async Task Typing_doesnt_read_the_files_again()
    {
        Ran("Insert a rectangle");
        var page = await OpenAsync();
        Ran("Insert a circle");

        page.Search = "insert";

        page.Past.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task The_apps_and_results_to_choose_from()
    {
        Ran("One", app: "opera.exe");
        Ran("Two");
        Ran("Three", app: "Excel");
        Ran("Four");

        var page = await OpenAsync();

        page.Apps.ShouldBe(["All apps", "Excel", "Opera", "Word"]);
        page.Results.ShouldBe(["All results", "Passed", "Found a problem", "VERA couldn't finish", "You stopped the test"]);
        (page.App, page.Result, page.OnlyStarred, page.CountText).ShouldBe(("All apps", "All results", false, null));
    }

    [Theory]
    [InlineData("Passed", "passed")]
    [InlineData("Found a problem", "failed")]
    [InlineData("VERA couldn't finish", "unfinished")]
    [InlineData("You stopped the test", "stopped")]
    public async Task One_result_can_be_looked_at(string result, string name)
    {
        Ran("passed");
        Ran("failed", verdict: "Failed");
        Ran("unfinished", verdict: "Inconclusive");
        Ran("stopped", verdict: "Inconclusive", stopped: true);
        var page = await OpenAsync();

        page.Result = result;

        (page.Past.ShouldHaveSingleItem().Name, page.CountText).ShouldBe((name, "1 of 4 tests"));
    }

    [Fact]
    public async Task Filters_work_together()
    {
        Ran("Rectangle", starred: true);
        Ran("Rectangle plain");
        Ran("Rectangle failed", verdict: "Failed", starred: true);
        Ran("Rectangle elsewhere", app: "opera.exe", starred: true);
        Ran("Circle", starred: true);
        var page = await OpenAsync();

        page.Search = "rectangle";
        page.CountText.ShouldBe("4 of 5 tests");
        page.App = "Word";
        page.CountText.ShouldBe("3 of 5 tests");
        page.Result = "Passed";
        page.CountText.ShouldBe("2 of 5 tests");
        page.OnlyStarred = true;

        (page.Past.ShouldHaveSingleItem().Name, page.CountText, page.NothingFits).ShouldBe(("Rectangle", "1 of 5 tests", false));
    }

    [Fact]
    public async Task Nothing_fits_and_Show_all_clears_every_filter()
    {
        Ran("Rectangle");
        var page = await OpenAsync();
        (page.NothingFits, page.ShowsSearch).ShouldBe((false, false));

        page.Search = "circle";
        page.OnlyStarred = true;
        page.App = "Word";
        page.Result = "Passed";
        (page.NothingFits, page.ShowsSearch, page.CountText).ShouldBe((true, true, "0 of 1 test"));

        var told = new List<string?>();
        page.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        await page.ShowAllCommand.RunAsync();

        (page.Search, page.App, page.Result, page.OnlyStarred, page.NothingFits, page.CountText).ShouldBe(("", "All apps", "All results", false, false, null));
        page.Past.ShouldHaveSingleItem();
        new[] { nameof(page.Search), nameof(page.App), nameof(page.Result), nameof(page.OnlyStarred) }.ShouldBeSubsetOf(told);
    }

    // A box that loses its list says nothing: that isn't a choice.
    [Fact]
    public async Task No_choice_in_a_filter_changes_nothing()
    {
        Ran("Rectangle");
        var page = await OpenAsync();

        page.App = null!;
        page.Result = null!;

        (page.App, page.Result, page.Past.Count).ShouldBe(("All apps", "All results", 1));
    }

    [Fact]
    public async Task The_search_shows_when_there_are_many_or_on_request()
    {
        for (var i = 0; i < 5; i++)
        {
            Ran($"Test {i}");
        }

        var page = await OpenAsync();
        page.ShowsSearch.ShouldBeFalse();

        ((ISearchPage)page).ShowSearch();
        page.ShowsSearch.ShouldBeTrue();

        Ran("Test 5");
        await _app.SettingsCommand.RunAsync();
        (await OpenAsync()).ShowsSearch.ShouldBeTrue();
    }

    [Fact]
    public async Task The_search_and_the_filters_stay_once_they_are_shown()
    {
        for (var i = 1; i <= 6; i++)
        {
            Ran($"Test {i}", when: Yesterday.AddMinutes(-i), starred: i == 1);
        }

        var page = await OpenAsync();
        page.OnlyStarred = true;
        await page.Past[0].DeleteCommand.RunAsync();
        page.OnlyStarred = false;
        (page.ShowsSearch, page.Past.Count).ShouldBe((true, 5));
        page.Search = "test 2";
        page.Search = "";
        page.ShowsSearch.ShouldBeTrue();

        // Until the page is left.
        await _app.SettingsCommand.RunAsync();
        (await OpenAsync()).ShowsSearch.ShouldBeFalse();
    }

    [Fact]
    public async Task A_row_shows_the_name_given_and_the_task_in_its_tip()
    {
        Ran("Insert a rectangle", title: "Box");
        Ran("Insert a circle");

        var page = await OpenAsync();

        page.Past.Select(r => (r.Name, r.Tip)).ShouldBe([("Insert a circle", "See how it went"), ("Box", "Insert a rectangle")], ignoreOrder: true);
    }

    [Fact]
    public async Task Any_name_fits_on_one_line()
    {
        Ran("task", title: "One\r\nTwo");
        Ran(new string('W', 2000));

        var page = await OpenAsync();

        page.Past.Select(r => r.Name).ShouldBe(["One Two", new string('W', 2000)], ignoreOrder: true);
        await page.Past.Single(r => r.Name.Length == 2000).DeleteCommand.RunAsync();
        page.DeletedText.ShouldBe($"“{new string('W', 80)}…” deleted.");
    }

    [Fact]
    public async Task Fifty_then_more()
    {
        for (var i = 1; i <= 120; i++)
        {
            Ran($"Test {i}", when: Yesterday.AddMinutes(-i));
        }

        var page = await OpenAsync();
        (page.Past.Count, page.HasMore).ShouldBe((50, true));
        await page.MoreCommand.RunAsync();
        (page.Past.Count, page.HasMore).ShouldBe((100, true));

        // As many after every change.
        await page.Past[0].DeleteCommand.RunAsync();
        (page.Past.Count, page.Past[^1].Name).ShouldBe((100, "Test 101"));
        await page.UndoCommand.RunAsync();
        (page.Past.Count, page.Past[0].Name, page.Past[^1].Name).ShouldBe((100, "Test 1", "Test 100"));
        await page.Past[0].StarCommand.RunAsync();
        await RenameAsync(page.Past[1], "Box");
        (page.Past.Count, page.Past[0].IsStarred, page.Past[1].Name).ShouldBe((100, true, "Box"));

        await page.MoreCommand.RunAsync();
        (page.Past.Count, page.HasMore).ShouldBe((120, false));

        // A new filter starts with fifty again.
        page.Search = "test";
        (page.Past.Count, page.HasMore).ShouldBe((50, true));
        await page.MoreCommand.RunAsync();
        page.Result = "Passed";
        page.Past.Count.ShouldBe(50);
        await page.MoreCommand.RunAsync();
        page.App = "Word";
        page.Past.Count.ShouldBe(50);
        await page.MoreCommand.RunAsync();
        page.OnlyStarred = true;
        page.OnlyStarred = false;
        page.Past.Count.ShouldBe(50);
    }

    [Fact]
    public async Task A_star_and_a_name_are_there_next_time()
    {
        Ran("Insert a rectangle");
        var page = await OpenAsync();

        await page.Past[0].StarCommand.RunAsync();
        await RenameAsync(page.Past[0], "  Box  ");

        (page.Past[0].IsStarred, page.Past[0].Name, page.Notice, _app.HasQuestion).ShouldBe((true, "Box", null, false));
        _vera.Past.List()[0].Named.ShouldBeTrue();
        await _app.SettingsCommand.RunAsync();
        page = await OpenAsync();
        (page.Past[0].IsStarred, page.Past[0].Name, page.Past[0].Test.Name).ShouldBe((true, "Box", "Insert a rectangle"));

        await page.Past[0].StarCommand.RunAsync();
        _vera.Past.List()[0].Starred.ShouldBeFalse();
    }

    [Fact]
    public async Task Rename_asks_with_the_name_and_Cancel_keeps_it()
    {
        Ran("Rectangle");
        var page = await OpenAsync();

        var renaming = page.Past[0].RenameCommand.RunAsync();
        var question = _app.Question.ShouldNotBeNull();
        (question.Text, question.Yes, question.No, question.Stay, question.Name).ShouldBe(("Name this test", "Save", "Cancel", null, "Rectangle"));
        question.Name = "Box";
        question.Close(Reply.No);
        await renaming;

        _vera.Past.List()[0].Title.ShouldBeNull();
    }

    [Fact]
    public async Task A_star_and_a_name_leave_the_saved_test_alone()
    {
        var saved = _vera.Saved.Save(new SavedTest("Rectangle", "Word", Yesterday, "Insert a rectangle"));
        Ran("Insert a rectangle", title: "Rectangle", savedId: saved.Id);
        var page = await OpenAsync();

        await page.Past[0].StarCommand.RunAsync();
        await RenameAsync(page.Past[0], "Box");

        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Name, now.When).ShouldBe(("Rectangle", saved.When));
        _vera.Past.List()[0].SavedId.ShouldBe(saved.Id);
    }

    [Fact]
    public async Task What_another_window_did_stays_after_a_star_or_a_name()
    {
        Ran("Rectangle");
        var page = await OpenAsync();

        _vera.Past.Update(_vera.Past.List()[0] with { Title = "Box", SavedId = "other" });
        await page.Past[0].StarCommand.RunAsync();

        (page.Past[0].Name, page.Past[0].IsStarred).ShouldBe(("Box", true));
        _vera.Past.Update(_vera.Past.List()[0] with { Starred = false });
        await RenameAsync(page.Past[0], "Circle");

        var now = _vera.Past.List().ShouldHaveSingleItem();
        (now.Title, now.Starred, now.SavedId).ShouldBe(("Circle", false, "other"));
    }

    // The button said "Star", so starred is what the tester gets.
    [Fact]
    public async Task A_star_another_window_gave_already_stays()
    {
        Ran("Rectangle");
        var page = await OpenAsync();
        _vera.Past.Update(_vera.Past.List()[0] with { Starred = true });

        await page.Past[0].StarCommand.RunAsync();

        _vera.Past.List()[0].Starred.ShouldBeTrue();
    }

    [Fact]
    public async Task A_row_that_doesnt_fit_any_more_goes()
    {
        Ran("Rectangle", starred: true);
        Ran("Circle");
        var page = await OpenAsync();
        page.OnlyStarred = true;

        await page.Past[0].StarCommand.RunAsync();
        (page.Past.Count, page.NothingFits, page.CountText).ShouldBe((0, true, "0 of 2 tests"));

        page.OnlyStarred = false;
        page.Search = "circle";
        await RenameAsync(page.Past[0], "Ellipse");
        page.Past.ShouldHaveSingleItem().Name.ShouldBe("Ellipse"); // Its task still has the word.
        page.Search = "ellipse";
        await RenameAsync(page.Past[0], "Round");
        page.Past.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_test_deleted_meanwhile_cant_be_starred_or_renamed(bool rename)
    {
        var test = Ran("Rectangle");
        Ran("Circle", when: Yesterday.AddHours(-1));
        var page = await OpenAsync();
        _vera.Past.Delete(test);

        await ChangeAsync(page.Past.Single(r => r.Name == "Rectangle"), rename);

        (page.Notice, page.Past.ShouldHaveSingleItem().Name).ShouldBe((Gone, "Circle"));
        _vera.Past.List().ShouldHaveSingleItem();

        // Said until the tester does something else.
        await page.Past[0].DeleteCommand.RunAsync();
        page.Notice.ShouldBeNull();
    }

    [Theory]
    [InlineData(false, "VERA couldn't save the star: The past test can't be read right now. Try again in a moment.")]
    [InlineData(true, "VERA couldn't save the name: The past test can't be read right now. Try again in a moment.")]
    public async Task A_test_that_cant_be_read_right_now_stays(bool rename, string said)
    {
        var test = Ran("Rectangle");
        var page = await OpenAsync();
        using (new FileStream(test.File!, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await ChangeAsync(page.Past[0], rename);

            (page.Past.ShouldHaveSingleItem().Name, page.Past[0].IsStarred, page.IsEmpty).ShouldBe(("Rectangle", false, false));
        }

        page.Notice.ShouldBe(said);
    }

    [Fact]
    public async Task Delete_doesnt_ask_and_Undo_brings_back_the_last_first()
    {
        Ran("One", when: Yesterday);
        Ran("Two", when: Yesterday.AddHours(-1));
        Ran("Three", when: Yesterday.AddHours(-2));
        var page = await OpenAsync();

        await page.Past[1].DeleteCommand.RunAsync();
        page.DeletedText.ShouldBe("“Two” deleted.");
        await page.Past[0].DeleteCommand.RunAsync();
        (page.DeletedText, _app.HasQuestion, _vera.Past.List().Count).ShouldBe(("“One” deleted.", false, 3));
        page.Past.Select(r => r.Name).ShouldBe(["Three"]);

        await page.UndoCommand.RunAsync();
        await page.UndoCommand.RunAsync();

        page.DeletedText.ShouldBeNull();
        page.Past.Select(r => r.Name).ShouldBe(["One", "Two", "Three"]);
        await _app.SettingsCommand.RunAsync();
        _vera.Past.List().Count.ShouldBe(3);
    }

    [Theory]
    [InlineData("Settings")]
    [InlineData("Saved tests")]
    [InlineData("an opened test")]
    public async Task Leaving_the_page_deletes_for_good(string way)
    {
        Ran("Rectangle", when: Yesterday);
        Ran("Circle", when: Yesterday.AddHours(-1));
        var page = await OpenAsync();
        await page.Past[0].DeleteCommand.RunAsync();

        await (way switch
        {
            "Settings" => _app.SettingsCommand.RunAsync(),
            "Saved tests" => _app.SavedCommand.RunAsync(),
            _ => page.Past[0].OpenCommand.RunAsync(),
        });

        _app.Page.ShouldNotBe(page);
        _vera.Past.List().ShouldHaveSingleItem().Name.ShouldBe("Circle");
    }

    [Fact]
    public async Task A_second_click_on_the_menu_keeps_Undo()
    {
        Ran("Rectangle");
        var page = await OpenAsync();
        await page.Past[0].DeleteCommand.RunAsync();

        await _app.PastCommand.RunAsync();

        _app.Page.ShouldBeSameAs(page);
        await page.UndoCommand.RunAsync();
        page.Past.ShouldHaveSingleItem();
    }

    // It isn't what the tester deleted any more, or nobody can tell.
    [Theory]
    [InlineData("starred")]
    [InlineData("renamed")]
    [InlineData("saved")]
    [InlineData("can't be read")]
    public async Task One_that_another_window_went_on_with_stays(string how)
    {
        var test = Ran("Rectangle");
        var page = await OpenAsync();
        await page.Past[0].DeleteCommand.RunAsync();
        if (how != "can't be read")
        {
            _vera.Past.Update(how switch
            {
                "starred" => test with { Starred = true },
                "renamed" => test with { Title = "Box" },
                _ => test with { SavedId = "saved" },
            });
        }

        using (how == "can't be read" ? new FileStream(test.File!, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            await _app.SettingsCommand.RunAsync();
        }

        _vera.Past.List().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task One_that_is_gone_already_is_no_problem()
    {
        var test = Ran("Rectangle");
        var page = await OpenAsync();
        await page.Past[0].DeleteCommand.RunAsync();
        _vera.Past.Delete(test);

        await _app.SettingsCommand.RunAsync();

        _app.IsSettings.ShouldBeTrue();
        _vera.Past.List().ShouldBeEmpty();
    }

    [Fact]
    public async Task Undo_of_a_test_that_is_gone_brings_nothing_back()
    {
        var test = Ran("Rectangle");
        var page = await OpenAsync();
        await page.Past[0].DeleteCommand.RunAsync();
        _vera.Past.Delete(test);

        await page.UndoCommand.RunAsync();

        (page.DeletedText, page.Past.Count, page.IsEmpty, page.Notice).ShouldBe((null, 0, true, Gone));
    }

    [Fact]
    public async Task The_filters_stay_after_a_delete()
    {
        Ran("Rectangle", app: "opera.exe", verdict: "Failed", starred: true);
        Ran("Circle");
        var page = await OpenAsync();
        (page.Search, page.App, page.Result, page.OnlyStarred) = ("rect", "Opera", "Found a problem", true);
        var apps = page.Apps;

        await page.Past[0].DeleteCommand.RunAsync();

        (page.Search, page.App, page.Result, page.OnlyStarred, page.CountText, page.NothingFits, page.IsEmpty).ShouldBe(("rect", "Opera", "Found a problem", true, "0 of 1 test", true, false));
        page.Apps.ShouldBeSameAs(apps); // A new list would empty the box.
        await page.UndoCommand.RunAsync();
        page.Past.ShouldHaveSingleItem().Name.ShouldBe("Rectangle");
    }

    // The list is read again, and none of the chosen app's is left.
    [Fact]
    public async Task The_chosen_app_stays_to_choose_when_its_last_test_is_gone()
    {
        var test = Ran("Rectangle", app: "opera.exe");
        Ran("Circle");
        var page = await OpenAsync();
        page.App = "Opera";
        _vera.Past.Delete(test);

        await page.Past[0].StarCommand.RunAsync();

        (page.App, page.NothingFits).ShouldBe(("Opera", true));
        page.Apps.ShouldBe(["All apps", "Opera", "Word"]);
    }

    [Fact]
    public async Task Delete_all_takes_also_what_is_hidden_and_has_no_Undo()
    {
        Ran("One", when: Yesterday);
        Ran("Two", when: Yesterday.AddHours(-1));
        Ran("Three", when: Yesterday.AddHours(-2));
        var page = await OpenAsync();
        await page.Past[0].DeleteCommand.RunAsync();
        page.Search = "two";

        var keeping = page.DeleteAllCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Text.ShouldStartWith("Delete all 2 past tests?");
        await _app.Question.NoCommand.RunAsync();
        await keeping;
        (page.DeletedText, _vera.Past.List().Count).ShouldBe(("“One” deleted.", 3));

        var deleting = page.DeleteAllCommand.RunAsync();
        await _app.Question!.YesCommand.RunAsync();
        await deleting;

        (page.IsEmpty, page.DeletedText, page.Past.Count).ShouldBe((true, null, 0));
        _vera.Past.List().ShouldBeEmpty();
    }

    [Fact]
    public async Task Delete_all_clears_the_filters()
    {
        Ran("Rectangle", app: "opera.exe", verdict: "Failed", starred: true);
        var page = await OpenAsync();
        (page.Search, page.App, page.Result, page.OnlyStarred) = ("rect", "Opera", "Found a problem", true);
        var told = new List<string?>();
        page.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        var deleting = page.DeleteAllCommand.RunAsync();
        await _app.Question!.YesCommand.RunAsync();
        await deleting;

        (page.Search, page.App, page.Result, page.OnlyStarred, page.CountText, page.NothingFits).ShouldBe(("", "All apps", "All results", false, null, false));
        page.Apps.ShouldBe(["All apps"]);

        // The box takes the choice again after its new list.
        told.LastIndexOf(nameof(page.App)).ShouldBeGreaterThan(told.LastIndexOf(nameof(page.Apps)));
    }

    // Also the name of a past test that was renamed before its result was opened.
    [Theory]
    [InlineData("before it was opened")]
    [InlineData("while it was open")]
    public async Task Save_on_a_result_keeps_the_star_and_the_name(string when)
    {
        var saved = _vera.Saved.Save(new SavedTest("Rectangle", "Word", Yesterday.AddDays(-1), "Insert a rectangle") { Steps = ["click Insert"] });
        var test = Ran("Insert a rectangle", title: "Rectangle", savedId: saved.Id);
        var changed = test with { Title = "Box", Named = true, Starred = true };
        if (when == "before it was opened")
        {
            _vera.Past.Update(changed);
        }

        await (await OpenAsync()).Past[0].OpenCommand.RunAsync();
        var result = _app.Page.ShouldBeOfType<ResultViewModel>();
        _vera.Past.Update(changed);

        await result.SaveCommand.RunAsync();

        result.SavedNote.ShouldBe("Saved.");
        var now = _vera.Past.List().ShouldHaveSingleItem();
        (now.Title, now.Starred, now.SavedId).ShouldBe(("Box", true, saved.Id));
        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe("Rectangle");
    }

    [Fact]
    public async Task Save_on_a_result_keeps_a_star_given_to_a_test_that_wasnt_saved()
    {
        var test = Ran("Insert a rectangle");
        await (await OpenAsync()).Past[0].OpenCommand.RunAsync();
        var result = _app.Page.ShouldBeOfType<ResultViewModel>();
        _vera.Past.Update(test with { Starred = true });

        var saving = result.SaveCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Close(Reply.Yes);
        await saving;

        var now = _vera.Past.List().ShouldHaveSingleItem();
        (now.Starred, now.Title, now.SavedId).ShouldBe((true, "Insert a rectangle", _vera.Saved.List().ShouldHaveSingleItem().Id));
    }

    [Fact]
    public async Task Save_on_a_result_of_a_deleted_saved_test_lists_the_run_by_the_new_name()
    {
        Ran("Insert a rectangle", title: "Rectangle", savedId: "deleted");

        var result = await SaveAsync(asked: "Insert a rectangle", answer: "Circle");

        result.SavedNote.ShouldBe("Saved as “Circle”. You find it under Saved tests.");
        _vera.Past.List()[0].Shown.ShouldBe("Circle");
    }

    [Fact]
    public async Task Save_on_a_result_of_a_saved_test_renamed_since_lists_the_run_by_the_new_name()
    {
        var saved = _vera.Saved.Save(new SavedTest("Rectangle", "Word", Yesterday.AddDays(-1), "Insert a rectangle") { Steps = ["click Insert"], ProposedByVera = true });
        Ran("Insert a rectangle", title: "Rectangle", savedId: saved.Id);
        _vera.Saved.Rename(saved.Id!, "Circle");
        await (await OpenAsync()).Past[0].OpenCommand.RunAsync();
        var result = _app.Page.ShouldBeOfType<ResultViewModel>();

        await result.SaveCommand.RunAsync();

        result.SavedNote.ShouldBe("Saved.");
        _vera.Past.List()[0].Shown.ShouldBe("Circle");
    }

    [Fact]
    public async Task Save_on_a_result_of_a_run_the_tester_named_starts_with_that_name_and_keeps_it()
    {
        Ran("Insert a rectangle");
        await RenameAsync((await OpenAsync()).Past[0], "Box");

        var result = await SaveAsync(asked: "Box", answer: "Circle");

        result.SavedNote.ShouldBe("Saved as “Circle”. You find it under Saved tests.");
        var now = _vera.Past.List()[0];
        (now.Shown, now.Named).ShouldBe(("Box", true));
    }

    // Opens the first past test and saves it, answering the question for a name.
    private async Task<ResultViewModel> SaveAsync(string asked, string answer)
    {
        await (await OpenAsync()).Past[0].OpenCommand.RunAsync();
        var result = _app.Page.ShouldBeOfType<ResultViewModel>();
        var saving = result.SaveCommand.RunAsync();
        var question = _app.Question.ShouldNotBeNull();
        question.Name.ShouldBe(asked);
        question.Name = answer;
        question.Close(Reply.Yes);
        await saving;
        return result;
    }

    private PastTest Ran(
        string name, string app = "Word", string verdict = "Passed", bool stopped = false, bool starred = false, string? title = null, string? savedId = null, DateTimeOffset? when = null) =>
        _vera.Past.Save(new PastTest(name, app, when ?? Yesterday, verdict, [new PastStep("click Insert", "Done", null, null)], true, stopped)
        {
            Starred = starred,
            Title = title,
            SavedId = savedId,
        });

    private async Task<PastTestsViewModel> OpenAsync()
    {
        if (_app.Page is null)
        {
            await _app.StartAsync();
        }

        await _app.PastCommand.RunAsync();
        return _app.Page.ShouldBeOfType<PastTestsViewModel>();
    }

    private async Task RenameAsync(PastRow row, string name)
    {
        var renaming = row.RenameCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Name = name;
        _app.Question.Close(Reply.Yes);
        await renaming;
    }

    private Task ChangeAsync(PastRow row, bool rename) => rename ? RenameAsync(row, "Box") : row.StarCommand.RunAsync();
}
