using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

/// <summary>The page with the saved tests: what it lists, finds, opens, renames and deletes.</summary>
[Collection(Ui.Collection)]
public sealed class SavedPageTests : IDisposable
{
    private const string Text = "Insert a rectangle";
    private const string Gone = "That test was deleted meanwhile.";

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public SavedPageTests() => _app = _vera.NewApp();

    /// <summary>Every way off the page.</summary>
    public static TheoryData<string> WaysOut => ["Settings", "the front page", "Past tests", "Test", "an opened test", "the icon"];

    private static DateTimeOffset Yesterday => DateTimeOffset.Now.AddDays(-1);

    private string SavedFolder => Path.Combine(_vera.FolderPath, "saved");

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task The_menu_leads_to_it()
    {
        await _app.StartAsync();
        await _app.Page.ShouldBeOfType<HomeViewModel>().SavedCommand.RunAsync();
        _app.Page.ShouldBeOfType<SavedTestsViewModel>().IsEmpty.ShouldBeTrue();
        (_app.HasMenu, _app.IsSaved, _app.IsTest, _app.IsPast, _app.IsSettings).ShouldBe((true, true, false, false, false));

        var told = new List<string?>();
        _app.PropertyChanged += (_, e) => told.Add(e.PropertyName);
        await _app.SettingsCommand.RunAsync();
        (_app.IsSaved, told.Contains(nameof(_app.IsSaved))).ShouldBe((false, true));
        await _app.SavedCommand.RunAsync();
        _app.IsSaved.ShouldBeTrue();
    }

    [Fact]
    public async Task While_VERA_writes_the_steps_it_waits_like_the_rest_of_the_menu()
    {
        var goOn = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => goOn.Task;
        var told = 0;
        _app.SavedCommand.CanExecuteChanged += (_, _) => told++;
        var making = (await WritingAsync(Text)).MakeStepsCommand.RunAsync();

        _app.SavedCommand.CanExecute().ShouldBeFalse();
        told = 0;
        goOn.SetResult(new StepProposal("Which document?", []));
        await making;

        (_app.SavedCommand.CanExecute(), told > 0).ShouldBe((true, true));
    }

    [Fact]
    public async Task Drafts_come_first_then_the_newest()
    {
        var old = DateTimeOffset.Now.AddDays(-40);
        Keep("Rectangle", Yesterday.AddDays(-1), "click Insert", "click Shapes", "expect the rectangle", " ");
        Keep("Circle", Yesterday, "click Insert");
        _vera.Saved.Save(new SavedTest("Only a text", "opera.exe", old, Text));
        _vera.Saved.Save(new SavedTest("", "Word", old, "the open one") { Asked = ["Insert a line\nand check it"], IsDraft = true });

        var page = await OpenAsync();

        page.IsEmpty.ShouldBeFalse();
        page.Rows.Select(r => (r.Name, r.Details, r.IsDraft, r.CanPick)).ShouldBe(
        [
            ("Insert a line", $"Not finished · Word · {Words.When(old)}", true, false),
            ("Circle", "Word · 1 step · not run yet", false, true),
            ("Rectangle", "Word · 3 steps · not run yet", false, true),
            ("Only a text", "Opera · no steps yet · not run yet", false, true),
        ]);
    }

    [Theory]
    [InlineData("Passed", false, "Passed")]
    [InlineData("Failed", false, "Found a problem")]
    [InlineData("Inconclusive", false, "VERA couldn't finish")]
    [InlineData("Inconclusive", true, "You stopped the test")]
    public async Task The_last_run_is_told(string verdict, bool stopped, string said)
    {
        var test = Keep("Rectangle", Yesterday.AddDays(-9), "click Insert");
        var when = DateTimeOffset.Now;
        Ran(test, when.AddDays(-2), "Passed");
        Ran(test, when, verdict, stopped);
        Ran(test, when.AddDays(-1), "Failed");
        Ran(null, when.AddMinutes(1), "Failed");

        var page = await OpenAsync();

        page.Rows.ShouldHaveSingleItem().Details.ShouldBe($"Word · 1 step · {said} today {when.ToLocalTime():HH:mm}");
    }

    [Fact]
    public async Task A_draft_that_is_open_somewhere_isnt_listed()
    {
        await WritingAsync(Text);
        _app.KeepDraft();
        using var otherVera = new FakeVera(_vera.FolderPath);
        var other = otherVera.NewApp();
        await other.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)other.Page!).Text = "Insert a circle";
        other.KeepDraft();
        Draft("Insert a line");
        _vera.Saved.List().Count.ShouldBe(3);

        (await OpenAsync()).Rows.ShouldHaveSingleItem().Name.ShouldBe("Insert a line");
        await other.SavedCommand.RunAsync();
        other.Page.ShouldBeOfType<SavedTestsViewModel>().Rows.ShouldHaveSingleItem().Name.ShouldBe("Insert a line");
    }

    [Fact]
    public async Task Any_name_fits_on_one_line()
    {
        const string script = "<script>alert(\"1\")</script> 🙂";
        Keep("One\r\nTwo", Yesterday);
        Keep(new string('W', 2000), Yesterday.AddHours(-1));
        Keep(script, Yesterday.AddHours(-2));
        _vera.Saved.Save(new SavedTest(" ", "Word", Yesterday.AddHours(-3), Text));

        var page = await OpenAsync();

        page.Rows.Select(r => r.Name).ShouldBe(["One Two", new string('W', 2000), script, Text]);
        await page.Rows[1].DeleteCommand.RunAsync();
        page.DeletedText.ShouldBe($"“{new string('W', 80)}…” deleted.");
        await page.Rows[1].DeleteCommand.RunAsync();
        page.DeletedText.ShouldBe($"“{script}” deleted.");
    }

    [Fact]
    public async Task A_click_opens_the_test_at_its_steps()
    {
        var test = Keep("Rectangle", Yesterday, "click Insert", "expect the rectangle");

        await (await OpenAsync()).Rows[0].OpenCommand.RunAsync();

        _app.Page.ShouldBeOfType<StepsViewModel>().Steps.Select(s => s.Text).ShouldBe(["click Insert", "expect the rectangle"]);
        (_app.Keeper.SavedId, _app.CanCloseNow).ShouldBe((test.Id, true));
    }

    [Fact]
    public async Task The_app_must_be_open()
    {
        Keep("Rectangle", Yesterday, "click Insert");
        _vera.Running.Clear();
        var page = await OpenAsync();

        await page.Rows[0].OpenCommand.RunAsync();

        (page.Notice, _app.Page == page, page.Rows.Count).ShouldBe(("Word isn't open. Open Word first, then try again.", true, 1));
        _vera.Running.Add(FakeVera.Word);
        await page.Rows[0].OpenCommand.RunAsync();
        _app.Page.ShouldBeOfType<StepsViewModel>();
    }

    [Fact]
    public async Task One_that_another_window_deleted_goes_from_the_list_when_it_is_opened()
    {
        var test = Keep("Rectangle", Yesterday, "click Insert");
        Keep("Circle", Yesterday.AddHours(-1), "click Insert");
        var page = await OpenAsync();
        _vera.Saved.Delete(test.Id!);

        await page.Rows[0].OpenCommand.RunAsync();

        (page.Notice, page.Rows.ShouldHaveSingleItem().Name).ShouldBe((Gone, "Circle"));
    }

    [Fact]
    public async Task Deleted_comes_back_with_Undo()
    {
        Keep("One", Yesterday);
        Keep("Two", Yesterday.AddHours(-1));
        Keep("Three", Yesterday.AddHours(-2));
        var page = await OpenAsync();
        page.DeletedText.ShouldBeNull();

        await page.Rows[1].DeleteCommand.RunAsync();
        page.DeletedText.ShouldBe("“Two” deleted.");
        await page.Rows[0].DeleteCommand.RunAsync();
        page.DeletedText.ShouldBe("“One” deleted.");
        page.Rows.Select(r => r.Name).ShouldBe(["Three"]);
        (_app.HasQuestion, _vera.Saved.List().Count).ShouldBe((false, 3));

        await page.UndoCommand.RunAsync();
        (page.DeletedText, page.Rows[0].Name, page.Rows.Count).ShouldBe(("“Two” deleted.", "One", 2));
        await page.UndoCommand.RunAsync();
        page.DeletedText.ShouldBeNull();
        page.Rows.Select(r => r.Name).ShouldBe(["One", "Two", "Three"]);

        await _app.SettingsCommand.RunAsync();
        _vera.Saved.List().Count.ShouldBe(3);
    }

    [Fact]
    public async Task The_last_one_deleted_leaves_an_empty_page_with_Undo()
    {
        Keep("One", Yesterday);
        var page = await OpenAsync();
        var told = new List<string?>();
        page.PropertyChanged += (_, e) => told.Add(e.PropertyName);

        await page.Rows[0].DeleteCommand.RunAsync();

        (page.IsEmpty, page.DeletedText).ShouldBe((true, "“One” deleted."));
        told.ShouldBeSubsetOf([nameof(page.Rows), nameof(page.HasMore), nameof(page.IsEmpty), nameof(page.NothingFound), nameof(page.ShowsSearch), nameof(page.DeletedText), nameof(page.RunText)]);
        new[] { nameof(page.Rows), nameof(page.IsEmpty), nameof(page.DeletedText) }.ShouldBeSubsetOf(told);
    }

    [Theory]
    [MemberData(nameof(WaysOut))]
    public async Task Leaving_the_page_deletes_for_good(string way)
    {
        Keep("Rectangle", Yesterday, "click Insert");
        Keep("Circle", Yesterday.AddHours(-1), "click Insert");
        Draft("Insert a line");
        var page = await OpenAsync();
        await page.Rows[2].DeleteCommand.RunAsync();
        await page.Rows[0].DeleteCommand.RunAsync();
        _vera.Saved.List().Count.ShouldBe(3);

        await LeaveAsync(page, way);

        _app.Page.ShouldNotBe(page);
        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe("Rectangle");
    }

    // Else the front page offers a draft that goes a moment later.
    [Fact]
    public async Task The_front_page_doesnt_offer_a_deleted_draft()
    {
        Draft("Insert a line");
        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();

        await _app.HomeCommand.RunAsync();

        _app.Page.ShouldBeOfType<HomeViewModel>().GoOnText.ShouldBeNull();
    }

    [Fact]
    public async Task A_second_click_on_the_menu_keeps_Undo()
    {
        Keep("Rectangle", Yesterday);
        var page = await OpenAsync();
        await page.Rows[0].DeleteCommand.RunAsync();

        await _app.SavedCommand.RunAsync();

        _app.Page.ShouldBeSameAs(page);
        await page.UndoCommand.RunAsync();
        page.Rows.ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(WindowCloseReason.WindowClosing)]
    [InlineData(WindowCloseReason.ApplicationShutdown)]
    [InlineData(WindowCloseReason.OSShutdown)]
    public Task Closing_VERA_deletes_for_good(WindowCloseReason reason) => Ui.RunAsync(async () =>
    {
        Keep("Rectangle", Yesterday);
        Keep("Circle", Yesterday.AddHours(-1));
        var window = await WindowAsync();
        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();

        Ui.CloseCore(window, reason, isProgrammatic: false, ignoreCancel: false);

        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe("Circle");
    });

    [Theory]
    [InlineData(Reply.Stay)]
    [InlineData(Reply.No)]
    public Task Only_really_closing_deletes_for_good(Reply reply) => Ui.RunAsync(async () =>
    {
        Keep("Rectangle", Yesterday);
        var window = await WindowAsync();
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        await WritingAsync(Text);
        var page = await OpenAsync();
        await page.Rows[0].DeleteCommand.RunAsync();

        window.Close();
        _app.Question.ShouldNotBeNull().Text.ShouldBe($"“{Text}” isn't saved. Save it before VERA closes?");
        _vera.Saved.List().ShouldContain(t => t.Name == "Rectangle");
        _app.Question.Close(reply);
        if (reply == Reply.No)
        {
            await FlowTests.Until(() => isClosed);
            _vera.Saved.List().ShouldBeEmpty();
            return;
        }

        await FlowTests.Until(() => !_app.HasQuestion);
        Dispatcher.UIThread.RunJobs();
        (isClosed, _app.Page == page, page.DeletedText).ShouldBe((false, true, "“Rectangle” deleted."));
        await page.UndoCommand.RunAsync();
        Ui.Close(window);
        _vera.Saved.List().ShouldContain(t => t.Name == "Rectangle");
    });

    // Its saved one goes, and the one saved in the question stays.
    [Fact]
    public Task The_test_being_made_can_be_saved_again_when_VERA_closes() => Ui.RunAsync(async () =>
    {
        var window = await WindowAsync();
        var isClosed = false;
        window.Closed += (_, _) => isClosed = true;
        var (_, test) = await SavedAsync("Rectangle");
        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();

        window.Close();
        _app.Question.ShouldNotBeNull().Name.ShouldBe("Rectangle");
        _app.Question.Close(Reply.Yes);
        await FlowTests.Until(() => isClosed);

        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Name, now.What, now.IsDraft, now.Id == test.Id).ShouldBe(("Rectangle", Text, false, false));
    });

    [Fact]
    public async Task A_file_in_use_leaves_the_test_there()
    {
        var test = Keep("Rectangle", Yesterday);
        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();
        using (Holding.Of(SavedFolder, test.Id!))
        {
            await _app.SettingsCommand.RunAsync();
        }

        (await OpenAsync()).Rows.ShouldHaveSingleItem().Name.ShouldBe("Rectangle");
    }

    // The same without a file, because root can delete any file.
    [Fact]
    public void One_that_cant_be_deleted_doesnt_stop_the_others()
    {
        var gone = new List<string>();
        var deleted = new Deleted<string>(s =>
        {
            Action delete = s switch
            {
                "in use" => () => throw new IOException(),
                "not allowed" => () => throw new UnauthorizedAccessException(),
                _ => () => gone.Add(s),
            };
            delete();
        });
        foreach (var item in new[] { "a", "in use", "b", "not allowed", "c" })
        {
            deleted.Add(item, key: item, name: item);
        }

        deleted.Finish();
        deleted.Finish();

        gone.ShouldBe(["a", "b", "c"], ignoreOrder: true);
        (deleted.Text, deleted.Has("a"), deleted.Has("in use")).ShouldBe((null, false, false));
    }

    // It isn't what the tester deleted any more, or nobody can tell.
    [Theory]
    [InlineData("saved over")]
    [InlineData("opened as a draft")]
    [InlineData("renamed")]
    [InlineData("can't be read")]
    public async Task One_that_another_window_went_on_with_stays(string how)
    {
        var test = how == "opened as a draft" ? Draft(Text) : Keep("Rectangle", Yesterday);
        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();
        using var other = new SavedTests(SavedFolder);
        switch (how)
        {
            case "saved over":
                other.Save(test with { What = "Insert a circle", When = DateTimeOffset.Now });
                break;
            case "opened as a draft":
                other.Take(test.Id!).ShouldBeTrue();
                break;
            case "renamed":
                other.Rename(test.Id!, "Box");
                break;
        }

        using (how == "can't be read" ? new FileStream(Path.Combine(SavedFolder, test.Id + ".json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            await _app.SettingsCommand.RunAsync();
        }

        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Name, now.What).ShouldBe(
            (how switch { "renamed" => "Box", "opened as a draft" => "", _ => "Rectangle" }, how == "saved over" ? "Insert a circle" : Text));
    }

    [Fact]
    public async Task One_that_is_gone_already_is_no_problem()
    {
        var test = Keep("Rectangle", Yesterday);
        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();
        _vera.Saved.Delete(test.Id!);

        await _app.SettingsCommand.RunAsync();

        _app.IsSettings.ShouldBeTrue();
        _vera.Saved.List().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("masina", true)]
    [InlineData("MAŞINĂ", true)] // The old ş, with a cedilla.
    [InlineData("tarii  roșie", true)] // Two words, one of the name and one of the task.
    [InlineData("word tarii", true)]
    [InlineData("inainte", true)] // What was asked before VERA's question.
    [InlineData("masini", false)]
    [InlineData("masina excel", false)]
    [InlineData(".exe", false)] // The tester never sees it.
    [InlineData("  ", true)]
    public async Task Search_doesnt_mind_marks_or_case(string search, bool isFound)
    {
        _vera.Saved.Save(new SavedTest("Mașină roșie", "word.exe", Yesterday, "Harta Țării") { Asked = ["Înainte de toate"] });
        Keep("Rectangle", Yesterday);
        var page = await OpenAsync();

        page.Search = search;

        page.Rows.Any(r => r.Name == "Mașină roșie").ShouldBe(isFound);
        page.Rows.Any(r => r.Name == "Rectangle").ShouldBe(string.IsNullOrWhiteSpace(search));
    }

    [Fact]
    public async Task The_search_shows_when_there_are_many()
    {
        for (var i = 1; i <= 6; i++)
        {
            Keep($"Test {i}", Yesterday.AddHours(-i));
        }

        var page = await OpenAsync();
        (page.ShowsSearch, page.NothingFound).ShouldBe((true, null));

        page.Search = "test 4";
        page.Rows.ShouldHaveSingleItem().Name.ShouldBe("Test 4");
        page.Rows[0].IsPicked = true;
        await page.Rows[0].DeleteCommand.RunAsync();

        // Five are left, but the box can't go from under the cursor.
        (page.ShowsSearch, page.IsEmpty, page.Rows.Count, page.NothingFound).ShouldBe((true, false, 0, "No saved test has “test 4”."));
        await page.UndoCommand.RunAsync();
        (page.Rows.ShouldHaveSingleItem().IsPicked, page.NothingFound).ShouldBe((true, null));

        await page.Rows[0].DeleteCommand.RunAsync();
        page.Search = "";
        // Nor when it is emptied.
        (page.ShowsSearch, page.Rows.Count, page.NothingFound).ShouldBe((true, 5, null));
    }

    [Fact]
    public async Task Rename_changes_only_the_name()
    {
        var test = Keep("Rectangle", Yesterday, "click Insert");
        Keep("Circle", Yesterday.AddHours(1));
        var page = await OpenAsync();

        await RenameAsync(page.Rows[1], "  Box  ");

        page.Rows.Select(r => r.Name).ShouldBe(["Circle", "Box"]);
        page.Notice.ShouldBeNull();
        var now = _vera.Saved.Find(test.Id).ShouldNotBeNull();
        (now.Name, now.When, now.Steps.Count).ShouldBe(("Box", test.When, 1));
    }

    [Fact]
    public async Task Rename_asks_with_the_name_and_Cancel_keeps_it()
    {
        Keep("Rectangle", Yesterday);
        var page = await OpenAsync();

        var renaming = page.Rows[0].RenameCommand.RunAsync();
        var question = _app.Question.ShouldNotBeNull();
        (question.Text, question.Yes, question.No, question.Stay, question.Name).ShouldBe(("Name this test", "Save", "Cancel", null, "Rectangle"));
        question.Name = "Box";
        question.Close(Reply.No);
        await renaming;

        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe("Rectangle");
    }

    // Its name is what is written in it.
    [Fact]
    public async Task A_draft_has_no_name_to_change()
    {
        Draft(Text);

        (await OpenAsync()).Rows[0].RenameCommand.CanExecute().ShouldBeFalse();
    }

    [Fact]
    public async Task A_draft_opened_after_a_rename_still_saves_over_its_test()
    {
        var test = Keep("Rectangle", Yesterday.AddDays(-1));
        _vera.Saved.Save(new SavedTest("", "Word", Yesterday, Text + " in red") { IsDraft = true, DraftOf = test.Id });
        var page = await OpenAsync();
        await RenameAsync(page.Rows[1], "Box");

        await page.Rows[0].OpenCommand.RunAsync();
        await SaveWithoutAQuestionAsync(_app.Page.ShouldBeOfType<WriteTestViewModel>());

        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Id, now.Name, now.What).ShouldBe((test.Id, "Box", Text + " in red"));
    }

    [Fact]
    public async Task A_test_deleted_meanwhile_cant_be_renamed()
    {
        var test = Keep("Rectangle", Yesterday);
        Keep("Circle", Yesterday.AddHours(-1));
        var page = await OpenAsync();
        _vera.Saved.Delete(test.Id!);

        await RenameAsync(page.Rows[0], "Box");

        page.Notice.ShouldBe(Gone);
        page.Rows.ShouldHaveSingleItem().Name.ShouldBe("Circle");
        _vera.Saved.List().ShouldHaveSingleItem();

        // Said until the tester does something else.
        await page.Rows[0].DeleteCommand.RunAsync();
        page.Notice.ShouldBeNull();
    }

    // Held for a moment, e.g. by a virus scanner: that isn't deleted.
    [Fact]
    public async Task A_test_that_cant_be_read_right_now_isnt_renamed()
    {
        var test = Keep("Rectangle", Yesterday);
        var page = await OpenAsync();
        using (new FileStream(Path.Combine(SavedFolder, test.Id + ".json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await RenameAsync(page.Rows[0], "Box");

            // The list isn't read again while the file can't be: the row would go.
            (page.Rows.ShouldHaveSingleItem().Name, page.IsEmpty).ShouldBe(("Rectangle", false));
        }

        page.Notice.ShouldBe("VERA couldn't save the name: The saved test can't be read right now. Try again in a moment.");
        _vera.Saved.List().ShouldHaveSingleItem().Name.ShouldBe("Rectangle");
    }

    [Fact]
    public async Task The_test_being_made_goes_on_under_its_new_name()
    {
        var (write, test) = await SavedAsync("Rectangle");
        await RenameAsync((await OpenAsync()).Rows[0], "Box");

        (_app.Keeper.SavedId, _app.Keeper.SavedName, _app.CanCloseNow, write.SavedNote).ShouldBe((test.Id, "Box", true, null));
        write.Text = Text + " in red";
        await SaveWithoutAQuestionAsync(write);

        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Name, now.What).ShouldBe(("Box", Text + " in red"));
    }

    [Fact]
    public async Task Deleting_the_test_being_made_leaves_it_unsaved()
    {
        var (write, _) = await SavedAsync("Rectangle");
        write.SavedNote.ShouldNotBeNull();
        _app.CanCloseNow.ShouldBeTrue();

        await (await OpenAsync()).Rows[0].DeleteCommand.RunAsync();

        // Nothing says that it is saved any more.
        (_app.CanCloseNow, _app.Keeper.SavedId, write.SavedNote).ShouldBe((false, null, null));
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBeSameAs(write);
        _vera.Saved.List().ShouldHaveSingleItem().IsDraft.ShouldBeTrue();

        var saving = write.SaveCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Name.ShouldBe("Rectangle");
        _app.Question.Close(Reply.Yes);
        await saving;
        var now = _vera.Saved.List().ShouldHaveSingleItem();
        (now.Name, now.What, now.IsDraft, _app.CanCloseNow).ShouldBe(("Rectangle", Text, false, true));
    }

    [Fact]
    public async Task Undo_makes_the_test_being_made_saved_again()
    {
        var (write, test) = await SavedAsync("Rectangle");
        Keep("Circle", Yesterday);
        var page = await OpenAsync();
        await page.Rows[0].DeleteCommand.RunAsync();
        await page.Rows[0].DeleteCommand.RunAsync();

        // A second went by.
        _app.KeepDraft();
        await page.UndoCommand.RunAsync();
        _app.CanCloseNow.ShouldBeFalse();
        await page.UndoCommand.RunAsync();

        (_app.CanCloseNow, _app.Keeper.SavedId, _app.Keeper.SavedName).ShouldBe((true, test.Id, "Rectangle"));
        _app.KeepDraft();
        _vera.Saved.List().Select(t => t.IsDraft).ShouldBe([false, false]);
        write.Text = Text + " in red";
        await SaveWithoutAQuestionAsync(write);
        _vera.Saved.Find(test.Id)!.What.ShouldBe(Text + " in red");
    }

    [Fact]
    public async Task Fifty_are_shown_and_more_on_request()
    {
        KeepNumbered(120);
        var page = await OpenAsync();
        (page.Rows.Count, page.HasMore).ShouldBe((50, true));

        await page.MoreCommand.RunAsync();
        (page.Rows.Count, page.HasMore).ShouldBe((100, true));

        // The next one moves up into the place of the deleted one.
        await page.Rows[0].DeleteCommand.RunAsync();
        (page.Rows.Count, page.Rows[^1].Name).ShouldBe((100, "Test 101"));
        await page.UndoCommand.RunAsync();
        (page.Rows.Count, page.Rows[0].Name, page.Rows[^1].Name).ShouldBe((100, "Test 1", "Test 100"));
        await RenameAsync(page.Rows[0], "Box");
        (page.Rows.Count, page.Rows[0].Name).ShouldBe((100, "Box"));

        await page.MoreCommand.RunAsync();
        (page.Rows.Count, page.HasMore).ShouldBe((120, false));

        // All tests are looked through, and a new search starts with fifty.
        page.Search = "test 115";
        page.Rows.ShouldHaveSingleItem().Name.ShouldBe("Test 115");
        page.Search = "test";
        (page.Rows.Count, page.HasMore).ShouldBe((50, true));
    }

    // Its file went away, and the list was read again.
    [Fact]
    public async Task Undo_of_a_test_that_is_gone_brings_nothing_back()
    {
        var one = Keep("One", Yesterday);
        var two = Keep("Two", Yesterday.AddHours(-1));
        var page = await OpenAsync();
        await page.Rows[0].DeleteCommand.RunAsync();
        _vera.Saved.Delete(one.Id!);
        _vera.Saved.Delete(two.Id!);
        await page.Rows[0].OpenCommand.RunAsync();

        await page.UndoCommand.RunAsync();

        (page.DeletedText, page.Rows.Count, page.IsEmpty, page.Notice).ShouldBe((null, 0, true, Gone));
    }

    [Fact]
    public async Task Undo_of_a_test_another_window_deleted_says_so()
    {
        var one = Keep("One", Yesterday);
        var page = await OpenAsync();
        await page.Rows[0].DeleteCommand.RunAsync();
        _vera.Saved.Delete(one.Id!);

        await page.UndoCommand.RunAsync();

        (page.Notice, page.Rows.Count, page.IsEmpty).ShouldBe((Gone, 0, true));
    }

    private void KeepNumbered(int count)
    {
        for (var i = 1; i <= count; i++)
        {
            Keep($"Test {i}", Yesterday.AddMinutes(-i), "click Insert");
        }
    }

    private async Task LeaveAsync(SavedTestsViewModel page, string way)
    {
        switch (way)
        {
            case "Settings":
                await _app.SettingsCommand.RunAsync();
                break;
            case "the front page":
                await _app.HomeCommand.RunAsync();
                break;
            case "Past tests":
                await _app.PastCommand.RunAsync();
                break;
            case "Test":
                await _app.TestCommand.RunAsync();
                break;
            case "an opened test":
                await page.Rows[0].OpenCommand.RunAsync();
                _app.Page.ShouldBeOfType<StepsViewModel>();
                break;
            case "the icon":
                await _app.OpenFromIconAsync(FakeVera.Word);
                _app.Page.ShouldBeOfType<WriteTestViewModel>();
                break;
        }
    }

    private async Task<SavedTestsViewModel> OpenAsync()
    {
        if (_app.Page is null)
        {
            await _app.StartAsync();
        }

        await _app.SavedCommand.RunAsync();
        return _app.Page.ShouldBeOfType<SavedTestsViewModel>();
    }

    private async Task<MainWindow> WindowAsync()
    {
        await _app.StartAsync();
        var window = new MainWindow(_app, _ => null);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private async Task RenameAsync(SavedRow row, string name)
    {
        var renaming = row.RenameCommand.RunAsync();
        _app.Question.ShouldNotBeNull().Name = name;
        _app.Question.Close(Reply.Yes);
        await renaming;
    }

    private async Task<WriteTestViewModel> WritingAsync(string text)
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = text;
        return write;
    }

    // Looks before it waits: nobody would answer the question.
    private async Task SaveWithoutAQuestionAsync(WriteTestViewModel write)
    {
        var saving = write.SaveCommand.RunAsync();
        _app.HasQuestion.ShouldBeFalse();
        await saving;
    }

    private async Task<(WriteTestViewModel Write, SavedTest Test)> SavedAsync(string name)
    {
        var write = await WritingAsync(Text);
        var saving = write.SaveCommand.RunAsync();
        _app.Question!.Name = name;
        _app.Question.Close(Reply.Yes);
        await saving;
        return (write, _vera.Saved.List().ShouldHaveSingleItem());
    }

    private SavedTest Keep(string name, DateTimeOffset when, params string[] steps) => _vera.Saved.Save(new SavedTest(name, "Word", when, Text) { Steps = steps });

    /// <summary>From an earlier start.</summary>
    private SavedTest Draft(string what) => _vera.Saved.Save(new SavedTest("", "Word", Yesterday, what) { IsDraft = true });

    private void Ran(SavedTest? test, DateTimeOffset when, string verdict, bool stopped = false) =>
        _vera.Past.Save(new PastTest(Text, "Word", when, verdict, [new PastStep("click Insert", "Done", null, null)], true, stopped) { SavedId = test?.Id });
}
