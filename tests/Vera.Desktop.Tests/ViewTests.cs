using System.Globalization;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Logging;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using SkiaSharp;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>
/// Every screen, really drawn, in light and dark. Set <c>VERA_UI_PICTURES</c> to a folder to keep the pictures and look at them.
/// </summary>
[Collection(Ui.Collection)]
public sealed class ViewTests : IDisposable
{
    private const string Name = "Make a new document and insert a rectangle";

    private static readonly TestPlan Plan = new(FakeSession.Steps("click the Insert tab", "click Shapes", "expect the rectangle"), LookAgain: false, ProposedByVera: true);

    private static readonly TaskSheet Understood = new(
        "A rectangle can be inserted in a new document", "Word is open with an empty document",
        [new PassCondition("A rectangle is shown in the document", ["expect the rectangle"]), new PassCondition("The rectangle is red", [])],
        ["Any size of rectangle counts, because the task doesn't say one"]);

    private static readonly TaskSheet Long = new(
        new string('W', 200), string.Join(' ', Enumerable.Repeat("<b>[link](http://x)</b>", 9)),
        [.. Enumerable.Range(0, 30).Select(i => new PassCondition($"{i}{new string(i % 2 == 0 ? 'W' : 'i', 190)}", [])), new PassCondition("A rectangle is shown", ["expect the rectangle"])],
        [.. Enumerable.Range(0, 10).Select(i => $"{i} {new string('m', 190)}")]);

    // Another site is open than the one the test is about.
    private static readonly TestPlan ToWikipedia = new(
        FakeSession.Steps("type \"wikipedia.org\" into the address bar", "press enter"), LookAgain: true, ProposedByVera: true,
        new TaskSheet("Searching for cats leads to an article with pictures", null, [], [])
        {
            Site = "wikipedia.org", Way = "From the address bar, because the search box on Google's page would only search for the site",
        })
    {
        Note = "Chrome shows google.com, so VERA opens wikipedia.org first.",
    };

    private static readonly string LongSite = $"{string.Join('.', Enumerable.Repeat(new string('w', 60), 4))}.org";

    private static readonly StepPart[] Clicked =
    [
        new(StepPartKind.Page, PartState.Done, "Document1 - Word"), new(StepPartKind.Find, PartState.Done, "tab \"Insert\""),
        new(StepPartKind.Do, PartState.Done, "clicked"), new(StepPartKind.Check, PartState.Done, "The screen changed"),
    ];

    private static readonly StepPart[] Clicking =
    [
        Clicked[0], new(StepPartKind.Find, PartState.Done, "button \"Shapes\""), new(StepPartKind.Do, PartState.Running, "Clicking…"), new(StepPartKind.Check, PartState.Waiting, ""),
    ];

    private static readonly StepPart[] Finding =
        [Clicked[0], new(StepPartKind.Find, PartState.Running, "Looking for it…"), new(StepPartKind.Do, PartState.Waiting, ""), new(StepPartKind.Check, PartState.Waiting, "")];

    private const string Busy = "The model is busy, trying again in 15 s";

    // What VERA gets from the model's client, and what the window says for it.
    private const string LimitReached = "The model's limit per minute is reached, trying again in 60 s";
    private const string LimitSaid = "Model limit reached, waiting 60 s";

    private static readonly TestPlan Twelve = Plan with { Steps = FakeSession.Steps([.. Enumerable.Range(1, 12).Select(i => $"click the button number {i}")]) };

    private readonly FakeVera _vera = new();

    public void Dispose() => _vera.Dispose();

    public static TheoryData<bool> Themes => [false, true];

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Home(bool dark) => ShowAsync("0-home", dark, app => app.StartAsync());

    [Theory]
    [InlineData(1040, false)]
    [InlineData(1040, true)]
    [InlineData(420, false)]
    [InlineData(420, true)]
    public Task Home_with_a_draft(int width, bool dark) => ShowAsync($"0-home-draft-{width}", dark, async app =>
    {
        _vera.Saved.Save(new SavedTest("", "Word", DateTimeOffset.Now, "Insert a rectangle") { IsDraft = true });
        await app.StartAsync();
    }, width, 640, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        var goOn = Find<Button>(window, b => b.IsEffectivelyVisible && Texts(b) is ["Go on with “Insert a rectangle”"]);
        Top(goOn).ShouldBeGreaterThan(Top(Find<Button>(window, b => b.Name == "Start")));

        // The app isn't open: it says so and stays.
        _vera.Running.Clear();
        Press(window, "Go on with “Insert a rectangle”");
        Dispatcher.UIThread.RunJobs();
        Texts(window).ShouldContain("Word isn't open. Open Word first, then try again.");
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        Save(window, $"0-home-draft-{width}-not-open-{(dark ? "dark" : "light")}");
    });

    // As long as a name gets, in the small window.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Home_with_a_long_draft(bool dark) => ShowAsync("0-home-draft-long-420", dark, async app =>
    {
        _vera.Saved.Save(new SavedTest("", "Word", DateTimeOffset.Now, string.Join(' ', Enumerable.Repeat("rectangle", 200))) { IsDraft = true });
        await app.StartAsync();
    }, 420, 640, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        var settings = Find<Button>(window, b => b.IsEffectivelyVisible && Texts(b) is ["Settings"]);
        (Top(settings) + settings.Bounds.Height).ShouldBeLessThan(window.ClientSize.Height);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Setup(bool dark) => ShowAsync("1-setup", dark, async app =>
    {
        _vera.IsOwnApp = true;
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unauthorized, "Add your Gemini key to use this AI.");
        _vera.Missing.Add(new PermissionInfo("Accessibility", "To find and press the app's buttons", true, true, () => { }));
        _vera.Missing.Add(new PermissionInfo("Screen Recording", "To see the app you test", true, false, () => { }));
        _vera.Missing.Add(new PermissionInfo("Input Monitoring", "To let Esc stop a test", false, false, () => { }));
        await app.StartAsync();
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Apps(bool dark) => ShowAsync("2-apps", dark, app =>
    {
        _vera.Running.AddRange([new(9, "Notes", "Groceries"), new(10, "Safari", "A very long title of a page about cats that doesn't fit in a tile"), new(11, "Calculator", "")]);
        app.PickApp();
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 620)]
    [InlineData(true, 620)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task Past_tests(bool dark, int width) => ShowAsync($"2-past-{width}", dark, async app =>
    {
        KeepPast();
        app.PickApp();
        await app.PastCommand.RunAsync();
    }, width, check: window =>
    {
        NothingIsTooWide(window);
        if (width < 700)
        {
            NothingIsCutOff(window);
        }

        Find<Button>(window, b => b.Name == "PasttestsItem").Classes.ShouldContain("selected");
        Find<Control>(window, c => AutomationProperties.GetName(c) == "Search");
        Find<Control>(window, c => AutomationProperties.GetName(c) == "App");
        Find<Control>(window, c => AutomationProperties.GetName(c) == "Result");

        // On one line, and beside the test in its middle.
        var (again, delete, tile) = (Find<Button>(window, b => b.Content as string == "Run again"), Find<Button>(window, b => b.Content as string == "Delete"),
            Find<Button>(window, b => b.Classes.Contains("tile")));
        Top(delete).ShouldBe(Top(again));
        if (width >= 700)
        {
            (Top(delete) + (delete.Bounds.Height / 2)).ShouldBe(Top(tile) + (tile.Bounds.Height / 2), 1);
        }

        // The star and the three buttons, all inside the window.
        foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content as string is "Run again" or "Rename" or "Delete"))
        {
            (button.TranslatePoint(new Point(button.Bounds.Width, 0), window)!.Value.X <= window.ClientSize.Width).ShouldBeTrue();
        }

        var page = (PastTestsViewModel)((AppViewModel)window.DataContext!).Page!;
        page.App = "Word";
        page.Result = "Passed";
        page.OnlyStarred = true;
        Dispatcher.UIThread.RunJobs();
        Shows(window).ShouldBe(["The box"]);
        Texts(window).ShouldContain("1 of 7 tests");
        NothingIsTooWide(window);
        Save(window, $"2-past-{width}-filtered-{(dark ? "dark" : "light")}");

        page.Search = "nothing like this";
        Dispatcher.UIThread.RunJobs();
        Texts(window).ShouldContain("No past test fits.");
        Texts(window).ShouldContain("0 of 7 tests");
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        Save(window, $"2-past-{width}-nothing-{(dark ? "dark" : "light")}");

        Press(window, "Show all");
        Shows(window).Count.ShouldBe(7);
        Find<TextBox>(window, b => b.Name == "SearchBox").Text.ShouldBeNullOrEmpty();
        Find<ComboBox>(window, b => b.Name == "AppBox").SelectedItem.ShouldBe("All apps");
        Find<ComboBox>(window, b => b.Name == "ResultBox").SelectedItem.ShouldBe("All results");
        Find<CheckBox>(window, _ => true).IsChecked.ShouldBe(false);

        // What is chosen in the boxes filters.
        Find<ComboBox>(window, b => b.Name == "ResultBox").SelectedItem = "Found a problem";
        Dispatcher.UIThread.RunJobs();
        Shows(window).ShouldHaveSingleItem();
        page.Result = "All results";

        Press(window, "Delete");
        NothingIsTooWide(window);
        Texts(window).ShouldContain($"“{Name} (1)” deleted.");
        Save(window, $"2-past-{width}-deleted-{(dark ? "dark" : "light")}");
        Press(window, "Undo");
        Shows(window).Count.ShouldBe(7);

        _vera.Running.Clear();
        Press(window, "Run again");
        Texts(window).ShouldContain("Word isn't open. Open Word first, then choose Run again.");
        Save(window, $"2-past-{width}-not-open-{(dark ? "dark" : "light")}");
    });

    [Theory]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    public Task Many_past_tests_are_shown_fifty_at_a_time(bool dark, int width) => ShowAsync($"2-past-more-{width}", dark, async app =>
    {
        KeepManyPast();
        app.PickApp();
        await app.PastCommand.RunAsync();
    }, width, 640, window =>
    {
        TileCount(window).ShouldBe(50);
        var scroller = Find<PastTestsView>(window, _ => true).GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        NothingIsTooWide(window);
        Save(window, $"2-past-more-{width}-end");

        var at = scroller.Offset.Y;
        Press(window, "Show more");
        TileCount(window).ShouldBe(100);
        scroller.Offset.Y.ShouldBe(at, 1);

        Click(window, window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Delete" && IsInView(b, window)));
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));
        Press(window, "Undo");
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));

        var app = (AppViewModel)window.DataContext!;
        Click(window, window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "Star" && IsInView(b, window)));
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));
        Click(window, window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Rename" && IsInView(b, window)));
        app.Question.ShouldNotBeNull().Name = "Box";
        app.Question.Close(Reply.Yes);
        Dispatcher.UIThread.RunJobs();
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));
    });

    // The row a button was on is gone or made anew, so the keyboard would be nowhere.
    [Fact]
    public Task The_keyboard_stays_on_the_past_tests() => ShowAsync("2-past-keys", dark: true, async app =>
    {
        KeepManyPast();

        // A test that isn't saved, so Run again asks first.
        await app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = "Insert a circle";
        await app.PastCommand.RunAsync();
    }, 420, 640, window =>
    {
        var app = (AppViewModel)window.DataContext!;
        var page = (PastTestsViewModel)app.Page!;

        On("Delete", 2);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("UndoButton");
        Type(window, PhysicalKey.Enter);
        Focused(window).Classes.ShouldContain("tile");
        Focused(window).DataContext.ShouldBeOfType<PastRow>().Name.ShouldBe("Test 3");

        On("Rename", 1);
        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Name = "Box";
        Type(window, PhysicalKey.Enter);
        Renaming("Box");
        Type(window, PhysicalKey.Enter);
        Type(window, PhysicalKey.Escape);
        Renaming("Box");

        Star(1);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("Star");
        Focused(window).DataContext.ShouldBeOfType<PastRow>().IsStarred.ShouldBeTrue();

        // Its row no longer fits, so it is gone.
        page.OnlyStarred = true;
        Dispatcher.UIThread.RunJobs();
        Star(0);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("SearchBox");

        On("Show all", 0);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("SearchBox");

        // A click shows no ring, and puts the keyboard nowhere.
        Press(window, "Delete");
        window.FocusManager!.GetFocusedElement().ShouldNotBe(Find<Button>(window, b => b.Name == "UndoButton"));
        Press(window, "Undo");
        (window.FocusManager!.GetFocusedElement() as Button)?.Classes.ShouldNotContain("tile");

        On("Run again", 1);
        var again = Focused(window);
        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Stay.ShouldBe("Stay here");
        Type(window, PhysicalKey.Escape); // "Stay here".
        Focused(window).ShouldBeSameAs(again);

        On("Delete all", 0);
        Type(window, PhysicalKey.Enter);
        Type(window, PhysicalKey.Enter); // "Keep".
        Focused(window).Name.ShouldBe("DeleteAll");

        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Close(Reply.Yes);
        Dispatcher.UIThread.RunJobs();
        Focused(window).Name.ShouldBe("SearchBox");

        // With few tests there is no search.
        _vera.Past.Save(new PastTest("One", "Word", DateTimeOffset.Now, nameof(Verdict.Passed), [], true));
        app.SettingsCommand.Execute();
        app.PastCommand.Execute();
        On("Delete all", 0);
        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Close(Reply.Yes);
        Dispatcher.UIThread.RunJobs();
        Focused(window).Name.ShouldBe("PasttestsItem");

        void On(string button, int row)
        {
            Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && (b.Content as string == button || Says(b, button)))
                .OrderBy(b => Top(b)).ElementAt(row).Focus(NavigationMethod.Tab);
        }

        void Star(int row)
        {
            Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Name == "Star")
                .OrderBy(b => Top(b)).ElementAt(row).Focus(NavigationMethod.Tab);
        }

        void Renaming(string name)
        {
            var button = Focused(window);
            (button as Button)?.Content.ShouldBe("Rename");
            button.DataContext.ShouldBeOfType<PastRow>().Name.ShouldBe(name);
        }
    });

    // All that a screen reader says of a button.
    [Fact]
    public Task The_buttons_of_a_past_test_say_which_one() => ShowAsync("2-past-read", dark: true, async app =>
    {
        _vera.Past.Save(new PastTest("Insert a rectangle", "Word", DateTimeOffset.Now, "Passed", [], true) { Title = "Rectangle" });
        app.PickApp();
        await app.PastCommand.RunAsync();
    }, check: window =>
    {
        ToolTip.GetTip(Find<Button>(window, b => b.Classes.Contains("tile"))).ShouldBe("Insert a rectangle");
        var star = Find<Button>(window, b => b.Name == "Star");
        (Read(star), ToolTip.GetTip(star)).ShouldBe(("Star “Rectangle”", "Star"));
        Read(Find<Button>(window, b => b.Content as string == "Run again")).ShouldBe("Run “Rectangle” again");
        Read(Find<Button>(window, b => b.Content as string == "Rename")).ShouldBe("Rename “Rectangle”");
        Read(Find<Button>(window, b => b.Content as string == "Delete")).ShouldBe("Delete “Rectangle”");

        Click(window, star);
        (Read(star), ToolTip.GetTip(star)).ShouldBe(("Remove the star from “Rectangle”", "Remove the star"));

        static string Read(Button button) => ControlAutomationPeer.CreatePeerForElement(button).GetName();
    });

    [Fact]
    public Task Ctrl_F_searches_the_past_tests_also_when_there_are_few() => ShowAsync("2-past-find", dark: true, async app =>
    {
        _vera.Past.Save(new PastTest("Insert a rectangle", "Word", DateTimeOffset.Now, "Passed", [], true));
        app.PickApp();
        await app.PastCommand.RunAsync();
    }, check: window =>
    {
        var box = () => window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "SearchBox");
        box().IsEffectivelyVisible.ShouldBeFalse();

        Type(window, PhysicalKey.F, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);

        box().IsEffectivelyVisible.ShouldBeTrue();
        box().IsFocused.ShouldBeTrue();
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 620)]
    [InlineData(true, 620)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task Saved_tests(bool dark, int width) => ShowAsync($"2-saved-{width}", dark, async app =>
    {
        KeepSaved();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, width, check: window =>
    {
        NothingIsTooWide(window);
        Shows(window).ShouldBe(["Insert a circle", LongName, Name, "Insert a line"]);
        Find<Button>(window, b => b.Name == "SavedtestsItem").Classes.ShouldContain("selected");
        window.GetVisualDescendants().OfType<TextBox>().ShouldNotContain(b => b.IsEffectivelyVisible);

        // Only the long name, and only where it has one line.
        var name = Find<TextBlock>(window, t => t.Text == Name);
        name.TextLayout.TextLines.ShouldNotContain(l => l.HasCollapsed);
        var delete = Find<Button>(window, b => b.Content as string == "Delete");
        (Top(delete) > Top(Find<TextBlock>(window, t => t.Text == "Insert a circle")) + 20).ShouldBe(width < 700);
        if (width < 700)
        {
            NothingIsCutOff(window);
        }

        ((SavedTestsViewModel)((AppViewModel)window.DataContext!).Page!).Rows[0].DeleteCommand.Execute();
        Press(window, "Delete");
        NothingIsTooWide(window);
        Shows(window).ShouldBe([Name, "Insert a line"]);
        var said = Find<TextBlock>(window, t => t.Text == $"“{LongName[..80].TrimEnd()}…” deleted.");
        IsInView(said, window).ShouldBeTrue();
        said.TextLayout.TextLines.ShouldNotContain(l => l.HasCollapsed);
        Save(window, $"2-saved-{width}-deleted-{(dark ? "dark" : "light")}");

        Press(window, "Undo");
        Shows(window).ShouldBe([LongName, Name, "Insert a line"]);
        Find<TextBlock>(window, t => t.Text == "“Insert a circle” deleted.");
        Press(window, "Undo");
        window.GetVisualDescendants().OfType<Button>().ShouldNotContain(b => b.IsEffectivelyVisible && Says(b, "Undo"));

        _vera.Running.Clear();
        Press(window, "Insert a line");
        Texts(window).ShouldContain("Word isn't open. Open Word first, then try again.");
        NothingIsTooWide(window);
        Save(window, $"2-saved-{width}-not-open-{(dark ? "dark" : "light")}");
    });

    // The next test is under the pointer then, and what is said names only the last one.
    [Fact]
    public Task A_double_click_deletes_one_saved_test() => ShowAsync("2-saved-double", dark: true, async app =>
    {
        KeepSaved();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        Press(window, "Delete");
        Press(window, "Delete");

        Shows(window).ShouldBe([LongName, Name, "Insert a line"]);
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task No_saved_tests(bool dark, int width) => ShowAsync($"2-saved-empty-{width}", dark, async app =>
    {
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, width, 640, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        Texts(window).ShouldContain("No saved tests yet. Press Save while you write a test, or on its result.");
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task Searching_the_saved_tests(bool dark, int width) => ShowAsync($"2-saved-search-{width}", dark, async app =>
    {
        KeepSaved();
        for (var i = 1; i < 30; i++)
        {
            _vera.Saved.Save(new SavedTest($"Test {i}", "Word", DateTimeOffset.Now.AddDays(-i - 9), "Insert a table"));
        }

        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, width, 640, window =>
    {
        NothingIsTooWide(window);
        var box = Find<TextBox>(window, b => b.Name == "SearchBox");
        AutomationProperties.GetName(box).ShouldBe("Search");
        box.Focus();
        window.KeyTextInput("line");
        Dispatcher.UIThread.RunJobs();
        Shows(window).ShouldBe(["Insert a line"]);
        box.IsFocused.ShouldBeTrue();

        window.KeyTextInput("s in Excel");
        Dispatcher.UIThread.RunJobs();
        Texts(window).ShouldContain("No saved test has “lines in Excel”.");
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        Save(window, $"2-saved-search-{width}-nothing-{(dark ? "dark" : "light")}");

        // From the end of a long list what happened can still be seen.
        box.Text = "";
        Dispatcher.UIThread.RunJobs();
        var scroller = Find<SavedTestsView>(window, _ => true).GetVisualDescendants().OfType<ScrollViewer>().First();
        for (var i = 0; i < 10; i++)
        {
            scroller.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
        }

        Click(window, Lowest(b => b.Content as string == "Delete"));
        IsInView(Find<TextBlock>(window, t => t.Text == "“Test 29” deleted."), window).ShouldBeTrue();
        _vera.Running.Clear();
        Click(window, Lowest(b => b.Classes.Contains("tile")));
        IsInView(Find<TextBlock>(window, t => t.Text == "Word isn't open. Open Word first, then try again."), window).ShouldBeTrue();
        Save(window, $"2-saved-search-{width}-end-{(dark ? "dark" : "light")}");

        Button Lowest(Func<Button, bool> which) =>
            window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && which(b)).MaxBy(b => Top(b))!;
    });

    // Made all at once they hold up the window's thread.
    [Theory]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    public Task Many_saved_tests_are_shown_fifty_at_a_time(bool dark, int width) => ShowAsync($"2-saved-more-{width}", dark, async app =>
    {
        KeepMany();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, width, 640, window =>
    {
        TileCount(window).ShouldBe(50);
        var scroller = Find<SavedTestsView>(window, _ => true).GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        NothingIsTooWide(window);
        Save(window, $"2-saved-more-{width}-end");

        var at = scroller.Offset.Y;
        Press(window, "Show more");
        TileCount(window).ShouldBe(100);
        scroller.Offset.Y.ShouldBe(at, 1);

        Click(window, window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Delete" && IsInView(b, window)));
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));
        Press(window, "Undo");
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));

        var app = (AppViewModel)window.DataContext!;
        Click(window, window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Rename" && IsInView(b, window)));
        app.Question.ShouldNotBeNull().Name = "Box";
        app.Question.Close(Reply.Yes);
        Dispatcher.UIThread.RunJobs();
        (TileCount(window), scroller.Offset.Y).ShouldBe((100, at));
    });

    [Fact]
    public Task A_search_of_many_saved_tests_makes_fifty_rows_at_most() => ShowAsync("2-saved-many-search", dark: true, async app =>
    {
        KeepMany();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        Find<TextBox>(window, b => b.Name == "SearchBox").Focus();
        foreach (var letter in "test 1")
        {
            window.KeyTextInput(letter.ToString());
            Dispatcher.UIThread.RunJobs();
            TileCount(window).ShouldBeInRange(1, 50);
        }
    });

    [Fact]
    public Task Tab_goes_down_the_saved_tests_and_on_after_Show_more() => ShowAsync("2-saved-tab", dark: true, async app =>
    {
        KeepMany();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, 1040, 640, window =>
    {
        Find<Button>(window, b => b.Classes.Contains("tile")).Focus(NavigationMethod.Tab);
        for (var i = 1; i <= 50; i++)
        {
            Number(Focused(window)).ShouldBe(i);
            // The tile, Rename, Delete, and the tick of the next one.
            Type(window, PhysicalKey.Tab);
            Type(window, PhysicalKey.Tab);
            Type(window, PhysicalKey.Tab);
            if (i < 50)
            {
                Focused(window).ShouldBeOfType<CheckBox>();
                Type(window, PhysicalKey.Tab);
            }
        }

        (Focused(window) as Button)?.Content.ShouldBe("Show more");
        Type(window, PhysicalKey.Enter);
        TileCount(window).ShouldBe(100);
        Focused(window).Classes.ShouldContain("tile");
        Number(Focused(window)).ShouldBe(51);
        IsInView(Focused(window), window).ShouldBeTrue();
    });

    // An error in what comes after the press would end VERA.
    [Fact]
    public Task Show_more_with_the_keyboard_survives_a_list_that_got_shorter() => ShowAsync("2-saved-more-shorter", dark: true, async app =>
    {
        KeepMany();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        var page = (SavedTestsViewModel)((AppViewModel)window.DataContext!).Page!;
        page.PropertyChanged += (_, e) => page.Search = e.PropertyName == nameof(page.HasMore) ? "no test is called that" : page.Search;
        Find<Button>(window, b => b.Content as string == "Show more").Focus(NavigationMethod.Tab);

        Type(window, PhysicalKey.Enter);

        page.Rows.ShouldBeEmpty();
    });

    [Fact]
    public Task Tab_reaches_every_saved_test_after_a_delete_a_search_and_a_scroll() => ShowAsync("2-saved-reach", dark: true, async app =>
    {
        for (var i = 1; i <= 30; i++)
        {
            _vera.Saved.Save(new SavedTest($"Test {i}", "Word", DateTimeOffset.Now.AddMinutes(-i), "Insert a table"));
        }

        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, 1040, 640, window =>
    {
        var page = (SavedTestsViewModel)((AppViewModel)window.DataContext!).Page!;

        // Far away with the wheel, then on from where the keyboard was.
        Find<Button>(window, b => b.Classes.Contains("tile")).Focus(NavigationMethod.Tab);
        for (var i = 0; i < 40; i++)
        {
            window.MouseWheel(new Point(500, 300), new Vector(0, -5));
            Dispatcher.UIThread.RunJobs();
        }

        Type(window, PhysicalKey.Tab);
        (Focused(window) as Button)?.Content.ShouldBe("Rename");
        Number(Focused(window)).ShouldBe(1);

        // Searched from a row.
        Find<TextBox>(window, b => b.Name == "SearchBox").Focus(NavigationMethod.Tab);
        window.KeyTextInput("test 3");
        Dispatcher.UIThread.RunJobs();
        Type(window, PhysicalKey.Tab);
        Number(Focused(window)).ShouldBe(3);

        page.Search = "";
        Dispatcher.UIThread.RunJobs();
        while (page.Rows.Count > 3)
        {
            page.Rows[^1].DeleteCommand.Execute();
        }

        Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Delete").Focus(NavigationMethod.Tab);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("UndoButton");
        var reached = new List<int>();
        for (var i = 0; i < 8; i++)
        {
            Type(window, PhysicalKey.Tab);
            if (Focused(window).Classes.Contains("tile"))
            {
                reached.Add(Number(Focused(window)));
            }
        }

        reached.ShouldBe([2, 3]);
    });

    // Nothing came back to go to, or the row is gone and there is no search box.
    [Fact]
    public Task The_keyboard_goes_on_when_there_is_no_row_to_go_to() => ShowAsync("2-saved-no-row", dark: true, async app =>
    {
        _vera.Saved.Save(new SavedTest("Rectangle", "Word", DateTimeOffset.Now, "Insert a rectangle"));
        _vera.Saved.Save(new SavedTest("Circle", "Word", DateTimeOffset.Now.AddDays(-1), "Insert a circle"));
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        var app = (AppViewModel)window.DataContext!;
        var page = (SavedTestsViewModel)app.Page!;

        RenameGone();
        Focused(window).Classes.ShouldContain("tile");

        RenameGone();
        Focused(window).Name.ShouldBe("SavedtestsItem");

        // The row that Undo brings back isn't found: to the search.
        _vera.Saved.Save(new SavedTest("Line", "Word", DateTimeOffset.Now, "Insert a line"));
        app.SettingsCommand.Execute();
        app.SavedCommand.Execute();
        Dispatcher.UIThread.RunJobs();
        page = (SavedTestsViewModel)app.Page!;
        page.Rows[0].DeleteCommand.Execute();
        page.Search = "nothing";
        Dispatcher.UIThread.RunJobs();
        Find<Button>(window, b => b.Name == "UndoButton").Focus(NavigationMethod.Tab);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("SearchBox");

        void RenameGone()
        {
            Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == "Rename").Focus(NavigationMethod.Tab);
            Type(window, PhysicalKey.Enter);
            _vera.Saved.Delete(page.Rows[0].Test.Id!);
            Type(window, PhysicalKey.Enter);
            app.HasQuestion.ShouldBeFalse();
        }
    });

    private static int TileCount(MainWindow window) => window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tile"));

    // The row a button was on is gone or made anew, so the keyboard would be nowhere.
    [Fact]
    public Task The_keyboard_stays_on_the_saved_tests() => ShowAsync("2-saved-keys", dark: true, async app =>
    {
        KeepMany();
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, 420, 640, window =>
    {
        var page = (SavedTestsViewModel)((AppViewModel)window.DataContext!).Page!;
        var app = (AppViewModel)window.DataContext!;

        On("Delete", 2);
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("UndoButton");

        // Far from where the row was, it is scrolled to.
        var scroller = Find<SavedTestsView>(window, _ => true).GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Type(window, PhysicalKey.Enter);
        var back = Focused(window);
        back.Classes.ShouldContain("tile");
        back.DataContext.ShouldBeOfType<SavedRow>().Name.ShouldBe("Test 3");
        IsInView(back, window).ShouldBeTrue();

        On("Rename", 1);
        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Name = "Box";
        Type(window, PhysicalKey.Enter);
        app.HasQuestion.ShouldBeFalse();
        Renaming("Box");

        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull();
        Type(window, PhysicalKey.Escape);
        app.HasQuestion.ShouldBeFalse();
        Renaming("Box");

        // The new name isn't found, so its row is gone.
        page.Search = "test";
        Dispatcher.UIThread.RunJobs();
        On("Rename", 0);
        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Name = "Circle";
        Type(window, PhysicalKey.Enter);
        Focused(window).Name.ShouldBe("SearchBox");

        // A click shows no ring, and puts the keyboard nowhere.
        Press(window, "Delete");
        window.FocusManager!.GetFocusedElement().ShouldNotBe(Find<Button>(window, b => b.Name == "UndoButton"));
        Press(window, "Undo");
        (window.FocusManager!.GetFocusedElement() as Button)?.Classes.ShouldNotContain("tile");

        void On(string button, int row)
        {
            Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content as string == button)
                .OrderBy(b => Top(b)).ElementAt(row).Focus(NavigationMethod.Tab);
        }

        void Renaming(string name)
        {
            var button = Focused(window);
            (button as Button)?.Content.ShouldBe("Rename");
            button.DataContext.ShouldBeOfType<SavedRow>().Name.ShouldBe(name);
        }
    });

    // All that a screen reader says of a button.
    [Fact]
    public Task The_buttons_of_a_saved_test_say_which_one() => ShowAsync("2-saved-read", dark: true, async app =>
    {
        _vera.Saved.Save(new SavedTest("Rectangle", "Word", DateTimeOffset.Now, "Insert a rectangle"));
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        ControlAutomationPeer.CreatePeerForElement(Find<Button>(window, b => b.Content as string == "Rename")).GetName().ShouldBe("Rename “Rectangle”");
        ControlAutomationPeer.CreatePeerForElement(Find<Button>(window, b => b.Content as string == "Delete")).GetName().ShouldBe("Delete “Rectangle”");
        ControlAutomationPeer.CreatePeerForElement(Find<CheckBox>(window, _ => true)).GetName().ShouldBe("Tick “Rectangle” to run it");
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task Saved_tests_that_are_ticked(bool dark, int width) => ShowAsync($"2-saved-picked-{width}", dark, async app =>
    {
        KeepMany();
        KeepSaved();
        app.PickApp();
        await app.SavedCommand.RunAsync();
        var page = (SavedTestsViewModel)app.Page!;
        page.Rows[1].IsPicked = true;
        page.Rows[3].IsPicked = true;
    }, width, 640, window =>
    {
        var run = Find<Button>(window, b => b.Name == "RunPicked");
        (run.Content, run.IsEffectivelyVisible).ShouldBe(("Run 2 tests", true));
        Texts(window).ShouldContain("They run one after another, in the app as the test before left it.");
        NothingIsTooWide(window);
        if (width < 700)
        {
            NothingIsCutOff(window);
        }

        // Not on the draft; and each beside its own test.
        window.GetVisualDescendants().OfType<CheckBox>().ShouldNotContain(b => b.IsEffectivelyVisible && ((SavedRow)b.DataContext!).IsDraft);
        foreach (var tick in window.GetVisualDescendants().OfType<CheckBox>().Where(b => b.IsEffectivelyVisible && IsInView(b, window)))
        {
            var tile = tick.FindAncestorOfType<Grid>()!.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tile"));
            (Top(tick) + (tick.Bounds.Height / 2)).ShouldBe(Top(tile) + (tile.Bounds.Height / 2), 1);
        }

        // Ticked at the end of a long list, the button that runs them is still there.
        Find<SavedTestsView>(window, _ => true).GetVisualDescendants().OfType<ScrollViewer>().First().ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Click(window, window.GetVisualDescendants().OfType<CheckBox>().Last(b => IsInView(b, window)));
        run.Content.ShouldBe("Run 3 tests");
        IsInView(run, window).ShouldBeTrue();
        Save(window, $"2-saved-picked-{width}-end-{(dark ? "dark" : "light")}");

        foreach (var row in ((SavedTestsViewModel)((AppViewModel)window.DataContext!).Page!).Rows)
        {
            row.IsPicked = false;
        }

        Dispatcher.UIThread.RunJobs();
        run.IsEffectivelyVisible.ShouldBeFalse();
        Texts(window).ShouldNotContain("They run one after another, in the app as the test before left it.");
    });

    // The button is off while VERA asks, and a button that is off loses the keyboard.
    [Fact]
    public Task The_keyboard_ticks_tests_and_goes_back_to_the_button_that_runs_them() => ShowAsync("2-saved-picked-keys", dark: true, async app =>
    {
        KeepSaved();
        await app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = "Insert a star";
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        var app = (AppViewModel)window.DataContext!;
        window.GetVisualDescendants().OfType<CheckBox>().First(b => b.IsEffectivelyVisible).Focus(NavigationMethod.Tab);
        Type(window, PhysicalKey.Space);
        Focused(window).ShouldBeOfType<CheckBox>().IsChecked.ShouldBe(true);

        Find<Button>(window, b => b.Name == "RunPicked").Focus(NavigationMethod.Tab);
        Type(window, PhysicalKey.Enter);
        app.Question.ShouldNotBeNull().Close(Reply.Stay);
        Dispatcher.UIThread.RunJobs();
        Focused(window).Name.ShouldBe("RunPicked");
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_test_of_a_row_runs(bool dark) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        KeepSaved();
        var tests = _vera.Saved.List().Where(t => t.Steps.Count == 3).ToList();
        _vera.Session.Run = (_, screen, _) =>
        {
            screen.Finished(FakeSession.Done(1, Plan.Steps[0], Picture()) with { Message = "clicked tab \"Insert\"", Parts = Clicked });
            screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, Clicking));
            return new TaskCompletionSource<TestResult>().Task;
        };
        var app = _vera.NewApp();
        app.PickApp();
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => null, guard);
        window.Show();
        _ = app.RunRowAsync([.. tests, .. tests, .. tests]);
        await FlowTests.Until(() => app.Page is RunViewModel { Current: not null });
        var floating = guard.Window.ShouldBeOfType<FloatingWindow>();
        floating.Background = dark ? Brushes.Black : Brushes.White;
        Dispatcher.UIThread.RunJobs();

        Save(floating, $"5-run-row-390-{(dark ? "dark" : "light")}");
        floating.Width.ShouldBe(390);
        Texts(floating).ShouldContain("Test 1 of 3");
        TheTopIsInView(floating, "Step 2 of 3", "Test 1 of 3");
        NothingIsCutOff(floating);

        // At the size it has, all of the step shows and nothing has to be scrolled.
        var page = Find<ScrollViewer>(floating, s => s.Name == "Page");
        page.Extent.Height.ShouldBeLessThanOrEqualTo(page.Viewport.Height);
        Ui.Close(window);
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task A_row_of_tests(bool dark, int width)
    {
        AppViewModel? ran = null;
        return ShowAsync($"7-row-{width}", dark, async app =>
        {
            KeepSaved();
            var now = DateTimeOffset.Now;
            _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Verdict = _vera.Session.Plans.Count == 1 ? Verdict.Passed : Verdict.Failed });
            var saved = _vera.Saved.List();
            var box = _vera.Saved.Save(new SavedTest("The box", "Word", now, "Insert a box") { Steps = ["click Box"] });
            var sums = _vera.Saved.Save(new SavedTest("Sums", "excel.exe", now, "Add up") { Steps = ["click Sum"] });

            // Not in this window: the page of a run writes to Avalonia's log when it goes.
            ran = _vera.NewApp();
            await ran.RunRowAsync([saved.Single(t => t.Name == Name), box, saved.Single(t => t.Name == LongName), saved.Single(t => t.Name == "Insert a line"), sums]);
            app.Show(ran.Page.ShouldBeOfType<SeriesViewModel>());
        }, width, 640, window =>
        {
            NothingIsTooWide(window);
            Texts(window).ShouldContain("2 of 5 passed");
            Texts(window).ShouldContain("Word, Opera, Excel");
            Texts(window).ShouldContain("Not run · VERA has to write its steps first: open it and press Make the steps.");
            Texts(window).ShouldContain("Not run · Excel isn't open.");
            if (width < 700)
            {
                NothingIsCutOff(window);
            }

            Find<Button>(window, b => b.Name == "TestItem").Classes.ShouldContain("selected");
            IsInView(Find<Button>(window, b => b.Content as string == "Run again"), window).ShouldBeTrue();

            // Why it didn't run can be read as well as how the others went.
            foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.DataContext is SeriesRow))
            {
                Contrast(((ISolidColorBrush)text.Foreground!).Color, Behind(text)).ShouldBeGreaterThanOrEqualTo(4.5, text.Text);
            }

            // The one that didn't run has nothing to open.
            Press(window, "Sums");
            ran!.Page.ShouldBeOfType<SeriesViewModel>();
            Press(window, "The box");
            ran.Page.ShouldBeOfType<ResultViewModel>().Headline.ShouldBe("Found a problem");
        });
    }

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task A_result_whose_report_is_saved(bool dark, int width) => ShowAsync($"7-result-report-{width}", dark, async app =>
    {
        app.PickReportFile = name => Task.FromResult<string?>(Path.Combine(_vera.FolderPath, name));
        var result = new ResultViewModel(app, Ran(Understood) with { Steps = [new PastStep("click Insert", "Done", "clicked", Picture())] }, _vera.Session);
        app.Show(result);
        await result.Report.SaveCommand.RunAsync();
    }, width, 640, ReportIsSaid);

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task A_row_whose_report_is_saved(bool dark, int width) => ShowAsync($"7-row-report-{width}", dark, async app =>
    {
        app.PickReportFile = name => Task.FromResult<string?>(Path.Combine(_vera.FolderPath, name));
        var ran = _vera.NewApp();
        await ran.RunRowAsync([_vera.Saved.Save(new SavedTest("The box", "Word", DateTimeOffset.Now, "Insert a box") { Steps = ["click Box"] })]);
        var row = ran.Page.ShouldBeOfType<SeriesViewModel>();
        ran.PickReportFile = app.PickReportFile;
        app.Show(row);
        await row.Report.SaveCommand.RunAsync();
    }, width, 640, ReportIsSaid);

    private static void ReportIsSaid(MainWindow window)
    {
        NothingIsTooWide(window);
        if (window.Width < 700)
        {
            NothingIsCutOff(window);
        }

        Find<TextBlock>(window, t => t.Text?.StartsWith("The report is saved.", StringComparison.Ordinal) == true).IsEffectivelyVisible.ShouldBeTrue();
        foreach (var name in (string[])["Open it", "Save a report", "Run again"])
        {
            var button = Find<Button>(window, b => b.Content as string == name || (b.Content as TextBlock)?.Text == name);
            button.IsEffectivelyEnabled.ShouldBeTrue();
            IsInView(button, window).ShouldBeTrue(name);
        }
    }

    // As low and narrow as the window can be made.
    [Fact]
    public Task The_whole_menu_fits_in_the_smallest_window() => ShowAsync("2-menu-smallest", dark: true, async app =>
    {
        app.PickApp();
        await app.SavedCommand.RunAsync();
    }, check: window =>
    {
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Dispatcher.UIThread.RunJobs();
        window.ClientSize.Height.ShouldBe(window.MinHeight);
        var items = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("menu"))
            .OrderBy(b => Top(b)).ToList();
        items.Count.ShouldBe(4);
        for (var i = 0; i < items.Count; i++)
        {
            var bottom = Top(items[i]) + items[i].Bounds.Height;
            items[i].Bounds.Height.ShouldBeGreaterThan(30);
            bottom.ShouldBeLessThanOrEqualTo(i + 1 < items.Count ? Top(items[i + 1]) : window.ClientSize.Height);
        }

        Save(window, "2-menu-smallest-window");
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Write(bool dark) => ShowAsync("3-write", dark, async app =>
    {
        await app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)app.Page!;
        await write.MakeStepsCommand.RunAsync();
        await write.ChangeCoverCommand.RunAsync();
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Write_with_talk(bool dark) => ShowAsync("3-write-talk", dark, async app =>
    {
        var replies = new Queue<string>(["Which document should the rectangle go in?", "Should it be filled with a color, or only have an outline?"]);
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal(replies.Dequeue(), []));
        await app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)app.Page!;
        write.Text = Name;
        await write.MakeStepsCommand.RunAsync();
        write.Text = $"{Name} in the document that is open";
        await write.MakeStepsCommand.RunAsync();
    }, 420, 640);

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task Back_from_the_steps_and_then_out_of_the_test(bool dark, int width) => ShowAsync($"3-write-steps-before-{width}", dark, async app =>
    {
        var steps = new StepsViewModel(app, _vera.Session, Name, Plan);
        app.Show(steps);
        await steps.BackCommand.RunAsync();
    }, width, 640, window =>
    {
        var app = (AppViewModel)window.DataContext!;
        NothingIsTooWide(window);
        NothingIsCutOff(window);

        Press(window, "Back to the steps");
        app.Page.ShouldBeOfType<StepsViewModel>().Steps.Count.ShouldBe(3);
        Press(window, "Back");
        app.Page.ShouldBeOfType<WriteTestViewModel>();
        app.HasQuestion.ShouldBeFalse();

        Press(window, "Back");
        app.HasQuestion.ShouldBeTrue();
        Save(window, $"3-write-leaving-{width}-{(dark ? "dark" : "light")}");
        NothingIsTooWide(window);
        NothingIsCutOff(window);
    });

    [Fact]
    public Task In_a_small_window_the_newest_line_is_in_view() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        await app.WriteTestAsync(FakeVera.Word);
        var window = Open(app);
        (window.Width, window.Height) = (420, 640);
        Dispatcher.UIThread.RunJobs();

        for (var i = 1; i <= 8; i++)
        {
            app.Talk.Tester($"Check number {i}");
            app.Talk.Vera($"Which document do you mean for number {i}?");
            Dispatcher.UIThread.RunJobs();
            var newest = Find<TextBlock>(window, t => t.Text == $"Which document do you mean for number {i}?");
            var scroll = newest.FindAncestorOfType<ScrollViewer>()!;
            var top = newest.TranslatePoint(default, scroll)!.Value.Y;
            top.ShouldBeGreaterThanOrEqualTo(0);
            (top + newest.Bounds.Height).ShouldBeLessThanOrEqualTo(scroll.Bounds.Height);
        }

        ((WriteTestViewModel)app.Page!).Text = Name;
        Press(window, "Make the steps");
        await FlowTests.Until(() => app.Page is StepsViewModel);
        Ui.Close(window);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Offer(bool dark) => ShowAsync("3-offer", dark, async app =>
    {
        await app.OpenFromIconAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = Name;
        await app.OpenFromIconAsync(_vera.Running[1]);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Steps(bool dark) => ShowAsync("4-steps", dark, async app =>
    {
        var steps = new StepsViewModel(app, _vera.Session, Name, new TestPlan(FakeSession.Steps("click the Insert tab", "click Delete", "expect the rectangle"), true, true));
        app.Show(steps);
        await steps.AddCommand.RunAsync();
        await steps.RunCommand.RunAsync();
    });

    [Theory]
    [InlineData(false, 1040, 720)]
    [InlineData(true, 1040, 720)]
    [InlineData(false, 420, 640)]
    [InlineData(true, 420, 640)]
    public Task Steps_with_one_deleted(bool dark, int width, int height) => ShowAsync($"4-steps-deleted-{width}", dark, async app =>
    {
        app.Show(new StepsViewModel(app, _vera.Session, Name, Twelve with { Steps = FakeSession.Steps("click the Insert tab", "click Shapes", "click Rectangle", "expect the rectangle") }));
        await ((StepsViewModel)app.Page!).Steps[2].DeleteCommand.RunAsync();
    }, width, height, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        var said = Find<TextBlock>(window, t => t.Text == "Step 3 deleted.");
        Top(said).ShouldBeGreaterThan(Top(Find<TextBox>(window, b => b.Text == "expect the rectangle")));
        Top(said).ShouldBeLessThan(Top(Find<Button>(window, b => b.Content as string == "Add a step")));

        Press(window, "Undo");
        ((StepsViewModel)((AppViewModel)window.DataContext!).Page!).Steps.Count.ShouldBe(4);
        window.GetVisualDescendants().OfType<TextBlock>().ShouldNotContain(t => t.IsEffectivelyVisible && t.Text == "Step 3 deleted.");
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task The_menu_of_a_step_moves_copies_and_inserts(bool dark) => ShowAsync("4-steps-menu", dark, OpenSteps, 420, 640, window =>
    {
        var steps = Shown(window);
        var more = Find<Button>(window, b => AutomationProperties.GetName(b) == "Move or copy this step");
        ToolTip.GetTip(more).ShouldBe("Move or copy this step");
        var items = OpenMenu(window, 0);
        items.Select(i => i.Header as string).ShouldBe(["Move up", "Move down", "Insert a step above", "Insert a step below", "Copy"]);
        items.Select(i => i.IsEffectivelyEnabled).ShouldBe([false, true, true, true, true]);
        SaveMenu(items[0], $"4-steps-menu-open-{(dark ? "dark" : "light")}");

        Choose(items[1]);
        steps.Steps.Select(s => s.Text).ShouldBe(["click Shapes", "click the Insert tab", "expect the rectangle"]);
        FocusedStep(window).ShouldBeSameAs(steps.Steps[1]);
        Choose(OpenMenu(window, 1)[0]);
        steps.Steps[0].Text.ShouldBe("click the Insert tab");
        Choose(OpenMenu(window, 0)[2]);
        FocusedStep(window).ShouldBeSameAs(steps.Steps[0]);
        Choose(OpenMenu(window, 0)[3]);
        FocusedStep(window).ShouldBeSameAs(steps.Steps[1]);
        Choose(OpenMenu(window, 2)[4]);
        steps.Steps.Select(s => s.Text).ShouldBe(["", "", "click the Insert tab", "click the Insert tab", "click Shapes", "expect the rectangle"]);
        FocusedStep(window).ShouldBeSameAs(steps.Steps[3]);
    });

    [Fact]
    public Task Alt_up_and_down_move_the_step_the_cursor_is_in() => ShowAsync("4-steps-alt", dark: true, OpenSteps, check: window =>
    {
        var steps = Shown(window);
        var row = steps.Steps[0];
        var box = Find<TextBox>(window, b => b.Text == row.Text);
        box.Focus();
        box.CaretIndex = 5;
        Dispatcher.UIThread.RunJobs();

        Key(window, PhysicalKey.ArrowDown);
        steps.Steps.Select(s => s.Text).ShouldBe(["click Shapes", "click the Insert tab", "expect the rectangle"]);
        FocusedStep(window).ShouldBeSameAs(row);
        Key(window, PhysicalKey.ArrowDown);
        steps.Steps[2].ShouldBeSameAs(row);
        Key(window, PhysicalKey.ArrowDown);
        steps.Steps[2].ShouldBeSameAs(row);
        Key(window, PhysicalKey.ArrowUp);
        steps.Steps[1].ShouldBeSameAs(row);
        FocusedStep(window).ShouldBeSameAs(row);
        var focused = (TextBox)window.FocusManager!.GetFocusedElement()!;
        focused.CaretIndex.ShouldBe(5);
        row.Text.ShouldBe("click the Insert tab");
    });

    [Theory]
    [InlineData(1040, 720)]
    [InlineData(420, 640)]
    public Task A_step_is_dragged_by_its_number(int width, int height) => ShowAsync($"4-steps-drag-{width}", dark: true, OpenSteps, width, height, window =>
    {
        var steps = Shown(window);
        var rows = steps.Steps.ToList();
        var from = Middle(window, Number(window, "1."));
        var under = new Point(from.X, Middle(window, Number(window, "3.")).Y + 5);

        window.MouseDown(from, MouseButton.Left);
        Drag(window, from, under);
        // It has moved before the button is let go.
        steps.Steps.ShouldBe([rows[1], rows[2], rows[0]]);
        window.MouseUp(under, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        steps.Steps.Select(s => s.Text).ShouldBe(["click Shapes", "expect the rectangle", "click the Insert tab"]);
        steps.Steps.Select(s => s.Number).ShouldBe([1, 2, 3]);
        FocusedStep(window).ShouldBeSameAs(rows[0]);
        // Let go: the pointer moves on without the step.
        window.MouseMove(from);
        Dispatcher.UIThread.RunJobs();
        steps.Steps[2].ShouldBeSameAs(rows[0]);

        // And up again, to the top.
        var last = Middle(window, Number(window, "3."));
        var top = new Point(last.X, Middle(window, Number(window, "1.")).Y - 5);
        window.MouseDown(last, MouseButton.Left);
        Drag(window, last, top);
        window.MouseUp(top, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        steps.Steps.ShouldBe(rows);
    });

    [Fact]
    public Task A_drag_that_ends_where_it_began_changes_nothing() => ShowAsync("4-steps-drag-back", dark: true, async app =>
    {
        await OpenSteps(app);
        var saving = ((StepsViewModel)app.Page!).SaveCommand.RunAsync();
        app.Question!.Close(Reply.Yes);
        await saving;
    }, check: window =>
    {
        var steps = Shown(window);
        var rows = steps.Steps.ToList();
        var note = steps.SavedNote.ShouldNotBeNull();
        var focused = 0;
        steps.Focus += (_, _) => focused++;
        var from = Middle(window, Number(window, "1."));
        var under = new Point(from.X, Middle(window, Number(window, "3.")).Y + 5);

        window.MouseDown(from, MouseButton.Left);
        Drag(window, from, under);
        Drag(window, under, from);
        window.MouseUp(from, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        steps.Steps.ShouldBe(rows);
        steps.SavedNote.ShouldBe(note);
        focused.ShouldBe(0);
    });

    [Fact]
    public Task A_step_is_dragged_past_what_the_window_shows() => DragAsync(Thirty, async (window, view, steps) =>
    {
        var row = steps.Steps[2];
        var from = Middle(window, Number(window, "3."));
        // Held still at the bottom edge: the page scrolls on by itself.
        var bottom = new Point(from.X, Middle(window, view).Y + (view.Bounds.Height / 2) - 4);
        window.MouseDown(from, MouseButton.Left);
        view.IsScrolling.ShouldBeFalse();
        Drag(window, from, bottom);
        await FlowTests.Until(() => steps.Steps.IndexOf(row) == 29);

        // And outside the window, above it.
        window.MouseMove(new Point(from.X, -30), RawInputModifiers.LeftMouseButton);
        await FlowTests.Until(() => steps.Steps.IndexOf(row) == 0 && Scroller(view).Offset.Y == 0);
        window.MouseUp(new Point(from.X, -30), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        view.IsScrolling.ShouldBeFalse();
    });

    [Fact]
    public Task Deleting_the_dragged_step_ends_the_drag() => DragAsync(["click a", "click b", "click c"], (window, view, steps) =>
    {
        var row = steps.Steps[0];
        DragDown(window);
        view.IsScrolling.ShouldBeTrue();

        // With the keys, while the mouse button is still held.
        Find<Button>(window, b => b.DataContext == row && AutomationProperties.GetName(b) == "Delete this step").Focus(NavigationMethod.Tab);
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        steps.Steps.ShouldNotContain(row);
        view.IsScrolling.ShouldBeFalse();
        view.Cursor.ShouldBeNull();
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public Task An_edge_scrolls_only_for_a_drag_toward_it(int edge) => DragAsync(Thirty, async (window, view, steps) =>
    {
        // Step 16 just inside the bottom (1) or top (-1) edge.
        var scroll = Scroller(view);
        var middle = Middle(window, view).Y;
        var near = middle + (edge * ((view.Bounds.Height / 2) - 24));
        scroll.Offset = new Vector(0, Middle(window, Number(window, "16.")).Y - near);
        Dispatcher.UIThread.RunJobs();
        var from = Middle(window, Number(window, "16."));
        from.Y.ShouldBe(near, 1);
        var away = from - new Point(0, edge * 12);
        var at = scroll.Offset.Y;

        window.MouseDown(from, MouseButton.Left);
        Drag(window, from, away);
        await TicksAsync(5);
        scroll.Offset.Y.ShouldBe(at);

        // Turned back toward the edge, still short of where it was pressed.
        Drag(window, away, from - new Point(0, edge * 2));
        await FlowTests.Until(() => (scroll.Offset.Y - at) * edge > 0);
        window.MouseUp(from, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    });

    [Fact]
    public Task The_wheel_scrolls_while_a_step_is_dragged() => DragAsync(Thirty, (window, view, steps) =>
    {
        var row = steps.Steps[2];
        var from = Middle(window, Number(window, "3."));
        var to = from + new Point(0, 60);
        window.MouseDown(from, MouseButton.Left);
        Drag(window, from, to);
        var at = steps.Steps.IndexOf(row);

        window.MouseWheel(to, new Vector(0, -4), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();

        Scroller(view).Offset.Y.ShouldBeGreaterThan(100);
        steps.Steps.IndexOf(row).ShouldBeGreaterThan(at + 2);
        window.MouseUp(to, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_very_tall_step_doesnt_block_a_drag() => DragAsync(["click a", Tall, "click b"], (window, view, steps) =>
    {
        var (a, tall) = (steps.Steps[0], steps.Steps[1]);
        var from = Middle(window, Number(window, "1."));
        // Only a little way into the tall step, far from its middle.
        var into = from + new Point(0, 70);
        window.MouseDown(from, MouseButton.Left);
        Drag(window, from, into);
        steps.Steps.Take(2).ShouldBe([tall, a]);

        // A hand that shakes doesn't swap them back and forth.
        window.MouseMove(into - new Point(0, 3), RawInputModifiers.LeftMouseButton);
        window.MouseMove(into, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        steps.Steps.Take(2).ShouldBe([tall, a]);

        Drag(window, into, from);
        steps.Steps.Take(2).ShouldBe([a, tall]);
        window.MouseUp(from, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_step_is_dragged_over_a_tall_one_in_a_scrolled_list() => DragAsync(
        [.. Enumerable.Range(1, 12).Select(i => $"click {i}"), Tall, "click b", "click c"], (window, view, steps) =>
        {
            var (tall, b) = (steps.Steps[12], steps.Steps[13]);
            var scroll = Scroller(view);
            scroll.Offset = new Vector(0, scroll.Extent.Height);
            Dispatcher.UIThread.RunJobs();
            var from = Middle(window, Number(window, "14."));
            var into = from - new Point(0, 70);

            window.MouseDown(from, MouseButton.Left);
            Drag(window, from, into);
            window.MouseUp(into, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();

            steps.Steps.Skip(12).Take(2).ShouldBe([b, tall]);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_page_that_goes_away_ends_the_drag(bool otherSteps) => DragAsync(["click a", "click b", "click c"], async (window, view, steps) =>
    {
        var row = steps.Steps[0];
        var app = (AppViewModel)window.DataContext!;
        await SaveAsync(app, steps);
        DragDown(window);

        if (otherSteps)
        {
            app.Show(new StepsViewModel(app, _vera.Session, Name, Plan));
        }
        else
        {
            app.PickApp();
        }

        Dispatcher.UIThread.RunJobs();

        view.IsScrolling.ShouldBeFalse();
        steps.Steps[2].ShouldBeSameAs(row);
        steps.SavedNote.ShouldBeNull();
    });

    [Fact]
    public Task A_question_ends_the_drag() => DragAsync(["click a", "click b", "click c"], async (window, view, steps) =>
    {
        var row = steps.Steps[0];
        var app = (AppViewModel)window.DataContext!;
        await SaveAsync(app, steps);
        var (from, to) = DragDown(window);

        var saving = app.AskAsync(new QuestionViewModel("Go on?", "Yes", "No"));
        Dispatcher.UIThread.RunJobs();

        view.IsScrolling.ShouldBeFalse();
        steps.SavedNote.ShouldBeNull();
        Drag(window, to, from);
        steps.Steps[2].ShouldBeSameAs(row);
        app.Question!.Close(Reply.No);
        await saving;
    });

    [Fact]
    public Task A_drag_whose_pointer_is_taken_away_ends() => DragAsync(["click a", "click b", "click c"], async (window, view, steps) =>
    {
        var row = steps.Steps[0];
        await SaveAsync((AppViewModel)window.DataContext!, steps);
        IPointer? pointer = null;
        window.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
        var (from, to) = DragDown(window);

        pointer!.Capture(null);
        Dispatcher.UIThread.RunJobs();

        view.IsScrolling.ShouldBeFalse();
        steps.SavedNote.ShouldBeNull();
        Drag(window, to, from);
        steps.Steps[2].ShouldBeSameAs(row);
        window.MouseUp(from, MouseButton.Left);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_keyboard_stays_after_delete_and_undo(bool keys) => ShowAsync("4-steps-focus", dark: true, OpenSteps, check: window =>
    {
        var steps = Shown(window);
        var row = steps.Steps[1];
        var delete = window.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetName(b) == "Delete this step").ElementAt(1);
        if (keys)
        {
            delete.Focus(NavigationMethod.Tab);
            Press(PhysicalKey.Enter);
        }
        else
        {
            Click(window, delete);
        }

        var undo = Find<Button>(window, b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Undo"));
        undo.IsFocused.ShouldBe(keys);
        if (keys)
        {
            Press(PhysicalKey.Enter);
        }
        else
        {
            Click(window, undo);
        }

        FocusedStep(window).ShouldBeSameAs(row);

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }
    });

    // Beside the icon the window is small.
    [Theory]
    [InlineData(false, 1040, 720)]
    [InlineData(true, 1040, 720)]
    [InlineData(false, 420, 640)]
    [InlineData(true, 420, 640)]
    public Task Steps_with_what_VERA_understood(bool dark, int width, int height) => ShowAsync($"4-steps-understood-{width}", dark, app =>
    {
        app.Show(new StepsViewModel(app, _vera.Session, Name, Plan with { Sheet = Understood }));
        return Task.CompletedTask;
    }, width, height, window =>
    {
        NothingIsCutOff(window);
        var card = Find<UnderstoodView>(window, _ => true);
        Top(card).ShouldBeGreaterThan(Top(Find<TextBlock>(window, t => t.Text == "VERA will do this")));
        Top(card).ShouldBeLessThan(Top(Find<TextBox>(window, _ => true)));
        Texts(card).ShouldBe([
            "What VERA understood", Understood.Goal, "Starts from", Understood.StartsFrom!, "Passes when", .. Understood.PassesWhen.Select(c => c.Text),
            "Leave out", "VERA assumed", .. Understood.Assumed,
        ], ignoreOrder: true);
        AutomationProperties.GetName(Find<Button>(window, b => Says(b, "Leave out"))).ShouldBe("Leave out: The rectangle is red");
        Find<Button>(window, b => b.Content as string == "Run the test").BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"4-steps-understood-{width}-end-{(dark ? "dark" : "light")}");

        Press(window, "Leave out");
        Texts(Find<UnderstoodView>(window, _ => true)).ShouldNotContain("The rectangle is red");
        window.GetVisualDescendants().OfType<TextBlock>().ShouldNotContain(t => t.IsEffectivelyVisible && TextOf(t).StartsWith("Nothing checks", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(false, 1040, 720)]
    [InlineData(true, 1040, 720)]
    [InlineData(false, 420, 640)]
    [InlineData(true, 420, 640)]
    public Task Steps_with_a_site(bool dark, int width, int height) => ShowAsync($"4-steps-site-{width}", dark, app =>
    {
        app.Show(new StepsViewModel(app, new FakeSession(new RunningAppInfo(5, "Chrome", "Google")), "search for cats on Wikipedia", ToWikipedia));
        return Task.CompletedTask;
    }, width, height, window =>
    {
        NothingIsCutOff(window);
        var card = Find<UnderstoodView>(window, _ => true);
        Texts(card).ShouldBe(["Where", "wikipedia.org", "not open yet", "Goal", ToWikipedia.Sheet!.Goal, "How", ToWikipedia.Sheet.Way!]);
        var where = Find<StackPanel>(window, p => AutomationProperties.GetName(p) == "Where: wikipedia.org, not open yet");
        ControlAutomationPeer.CreatePeerForElement(where).GetName().ShouldBe("Where: wikipedia.org, not open yet");
        var label = Find<Border>(window, b => b.Classes.Contains("quiet"));
        ((ISolidColorBrush)label.Background!).Color.A.ShouldBe((byte)0);
        var note = Find<TextBlock>(window, t => t.Text == ToWikipedia.Note);
        Top(note).ShouldBeGreaterThan(Top(card) + card.Bounds.Height);
        Top(note).ShouldBeLessThan(Top(Find<TextBox>(window, _ => true)));

        // The whole step can be read, on two lines when there is no room.
        var step = Find<TextPresenter>(window, t => t.Text == "type \"wikipedia.org\" into the address bar");
        step.TextLayout.TextLines.Count.ShouldBe(width < 500 ? 2 : 1);
        step.TextLayout.Width.ShouldBeLessThanOrEqualTo(step.Bounds.Width + 1);

        // The border is quiet, but not where the tester types.
        var field = step.FindAncestorOfType<TextBox>()!;
        var border = field.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PART_BorderElement");
        var quiet = ((ISolidColorBrush)border.BorderBrush!).Color;
        field.Focus();
        Dispatcher.UIThread.RunJobs();
        ((ISolidColorBrush)border.BorderBrush!).Color.ShouldNotBe(quiet);
        Find<Button>(window, b => b.Content as string == "Run the test").BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"4-steps-site-{width}-end-{(dark ? "dark" : "light")}");

        // Tab goes on to the menu and the ✕, which have no box of their own, so the focus rectangle has to show where the keyboard is.
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        AutomationProperties.GetName(Find<Button>(window, b => b.IsFocused)).ShouldBe("Move or copy this step");
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var delete = Find<Button>(window, b => b.IsFocused);
        AutomationProperties.GetName(delete).ShouldBe("Delete this step");
        var focus = AdornerLayer.GetAdornerLayer(delete)!.Children.Single(c => AdornerLayer.GetAdornedElement(c) == delete);
        focus.IsEffectivelyVisible.ShouldBeTrue();
        focus.Bounds.Size.ShouldBe(delete.Bounds.Size);
        Save(window, $"4-steps-site-{width}-focus-{(dark ? "dark" : "light")}");

        ((StepsViewModel)((AppViewModel)window.DataContext!).Page!).Steps[1].Text = "press tab";
        Dispatcher.UIThread.RunJobs();
        Texts(card).ShouldBe(["Where", "wikipedia.org", "Goal", ToWikipedia.Sheet.Goal, "How", ToWikipedia.Sheet.Way!]);
        AutomationProperties.GetName(where).ShouldBe("Where: wikipedia.org");
        note.IsEffectivelyVisible.ShouldBeFalse();
    });

    [Theory]
    [InlineData(false, 1040, 720)]
    [InlineData(true, 420, 640)]
    public Task A_result_with_a_site(bool dark, int width, int height) => ShowAsync($"7-result-site-{width}", dark, app =>
    {
        app.Show(new ResultViewModel(app, Ran(ToWikipedia.Sheet!), _vera.Session));
        return Task.CompletedTask;
    }, width, height, window =>
    {
        NothingIsCutOff(window);
        Texts(Find<UnderstoodView>(window, _ => true)).ShouldBe(["Where", "wikipedia.org", "Goal", ToWikipedia.Sheet!.Goal, "How", ToWikipedia.Sheet.Way!]);
    });

    // As a saved test can have it; the longest name a site can have is as wide as any window.
    [Fact]
    public Task A_sheet_with_only_a_long_site_still_shows() => ShowAsync("4-steps-only-site", dark: true, app =>
    {
        app.Show(new StepsViewModel(app, _vera.Session, Name, ToWikipedia with { Sheet = new TaskSheet("", null, [], []) { Site = LongSite } }));
        return Task.CompletedTask;
    }, 420, 640, window =>
    {
        NothingIsTooWide(window);
        Texts(Find<UnderstoodView>(window, _ => true)).ShouldBe(["Where", LongSite, "not open yet"]);
    });

    [Theory]
    [InlineData(false, 1040, 720)]
    [InlineData(true, 1040, 720)]
    [InlineData(false, 420, 640)]
    [InlineData(true, 420, 640)]
    public Task A_result_with_what_VERA_understood(bool dark, int width, int height) => ShowAsync($"7-result-understood-{width}", dark, app =>
    {
        var sheet = Understood with { PassesWhen = [.. Understood.PassesWhen, new PassCondition("The document is still open", ["expect the document"])] };
        app.Show(new ResultViewModel(app, Ran(sheet), _vera.Session));
        return Task.CompletedTask;
    }, width, height, window =>
    {
        NothingIsCutOff(window);
        var card = Find<UnderstoodView>(window, _ => true);
        Top(card).ShouldBeGreaterThan(Top(Find<TextBlock>(window, t => t.Text == "Found a problem")));
        Top(card).ShouldBeLessThan(Top(Find<ListBox>(window, _ => true)));
        Texts(card).ShouldBe([
            "What VERA understood", Understood.Goal, "Starts from", Understood.StartsFrom!, "Passes when", .. Understood.PassesWhen.Select(c => c.Text),
            "The document is still open", "Not met", "Not checked", "Met", "VERA assumed", .. Understood.Assumed,
        ], ignoreOrder: true);
        Find<Image>(window, _ => true).BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"7-result-understood-{width}-end-{(dark ? "dark" : "light")}");
    });

    // The next condition moves under the pointer when one is left out.
    [Fact]
    public Task A_double_click_leaves_out_one_condition() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        var sheet = Understood with { PassesWhen = [.. Understood.PassesWhen, new PassCondition("The rectangle is big", [])] };
        var steps = new StepsViewModel(app, _vera.Session, Name, Plan with { Sheet = sheet });
        var window = Open(app);
        app.Show(steps);

        Press(window, "Leave out");
        var button = Find<Button>(window, b => Says(b, "Leave out"));
        AutomationProperties.GetName(button).ShouldBe("Leave out: The rectangle is big");
        Press(window, "Leave out");

        steps.Understood!.Conditions.Select(c => c.Text).ShouldBe(["A rectangle is shown in the document", "The rectangle is big"]);
        await Task.CompletedTask;
        Ui.Close(window);
    });

    // Only the page with what VERA understood above the steps stays where it is when the list shows a step.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_page_follows_the_list_only_without_a_sheet(bool understood) => Ui.RunAsync(() =>
    {
        var app = _vera.NewApp();
        var window = Open(app);
        (window.Width, window.Height) = (420, 480);
        app.Show(new ResultViewModel(app, Ran(Understood) with { Sheet = understood ? Understood : null }, _vera.Session));
        Dispatcher.UIThread.RunJobs();
        var list = Find<ListBox>(window, _ => true);
        var page = list.FindAncestorOfType<ScrollViewer>()!;
        page.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        var end = page.Offset.Y;
        end.ShouldBeGreaterThan(0);

        // A request the list's own scrolling didn't take, as when the list shows the step it picked.
        var item = list.ContainerFromIndex(0)!;
        list.GetVisualDescendants().OfType<ScrollViewer>().First().RaiseEvent(
            new RequestBringIntoViewEventArgs { RoutedEvent = Control.RequestBringIntoViewEvent, TargetObject = item, TargetRect = new Rect(item.Bounds.Size) });
        Dispatcher.UIThread.RunJobs();

        if (understood)
        {
            page.Offset.Y.ShouldBe(end);
        }
        else
        {
            page.Offset.Y.ShouldBeLessThan(end);
        }

        Ui.Close(window);
        return Task.CompletedTask;
    });

    // The model's words: as text, whatever they say, and never wider than the window.
    [Theory]
    [InlineData(1040, 720)]
    [InlineData(420, 640)]
    public Task A_very_long_sheet_fits_the_steps_page(int width, int height) => ShowAsync($"4-steps-long-{width}", dark: false, app =>
    {
        app.Show(new StepsViewModel(app, _vera.Session, Name, Plan with { Sheet = Long }));
        return Task.CompletedTask;
    }, width, height, window =>
    {
        NothingIsTooWide(window);
        var run = Find<Button>(window, b => b.Content as string == "Run the test");
        run.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        IsInView(run, window).ShouldBeTrue();
    });

    [Theory]
    [InlineData(1040, 720)]
    [InlineData(420, 640)]
    public Task A_very_long_sheet_fits_the_result(int width, int height) => ShowAsync($"7-result-long-{width}", dark: false, app =>
    {
        app.Show(new ResultViewModel(app, Ran(Long), _vera.Session));
        return Task.CompletedTask;
    }, width, height, window =>
    {
        NothingIsTooWide(window);
        Top(Find<UnderstoodView>(window, _ => true)).ShouldBeGreaterThan(Top(Find<TextBlock>(window, t => t.Text == "Found a problem")));
        IsInView(Find<Button>(window, b => b.Content as string == "Run again"), window).ShouldBeTrue();
        var steps = Find<ListBox>(window, _ => true);
        steps.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        IsInView(steps, window).ShouldBeTrue();
        IsInView(Find<Button>(window, b => b.Content as string == "Run again"), window).ShouldBeTrue();
    });

    [Theory]
    [InlineData(false, false, 390, 300)]
    [InlineData(true, false, 390, 300)]
    [InlineData(false, true, 390, 760)]
    [InlineData(true, true, 390, 760)]
    [InlineData(false, true, 920, 700)]
    [InlineData(true, true, 920, 700)]
    public Task Run(bool dark, bool details, int width, int height) => ShowRunAsync($"5-run-{(details ? "open" : "hidden")}-{width}", dark, details, screen =>
    {
        screen.Finished(FakeSession.Done(1, Plan.Steps[0], Picture()) with { Message = "clicked tab \"Insert\"", Parts = Clicked });
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, Clicking));
    }, width, height, (window, _) =>
    {
        LinesStandOut(window);
        LinesStartUnderTheText(window);
        if (details)
        {
            Texts(window).ShouldContain("Clicking…");
            Texts(window).ShouldContain("Did it work?");
            Texts(window).ShouldNotContain("The screen changed");
            window.GetVisualDescendants().OfType<PathIcon>().Count(i => i.IsEffectivelyVisible && i.Classes.Contains("mark")).ShouldBe(4);

            // The dot of what waits is small, in the middle of the place the other icons fill.
            PathIcon Icon(PartState state) => Find<PathIcon>(window, i => i.Classes.Contains("small") && (i.DataContext as StepPartLine)?.State == state);
            Point Middle(PathIcon icon) => icon.TranslatePoint(new Point(icon.Bounds.Width / 2, icon.Bounds.Height / 2), icon.GetVisualParent<Grid>()!)!.Value;
            var (dot, mark) = (Icon(PartState.Waiting), Icon(PartState.Done));
            (dot.Bounds.Size, mark.Bounds.Size).ShouldBe((new Size(6, 6), new Size(12, 12)));
            Middle(dot).ShouldBe(Middle(mark));
            Find<TextBlock>(window, t => t.Text == "Check").Bounds.X.ShouldBe(Find<TextBlock>(window, t => t.Text == "Page").Bounds.X);
        }
    });

    // Why VERA didn't use the other place stands under the one it used.
    [Theory]
    [InlineData(false, 390)]
    [InlineData(true, 390)]
    [InlineData(true, 920)]
    public Task A_step_with_another_place(bool dark, int width) => ShowRunAsync($"5-run-note-{width}", dark, details: true, screen =>
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, [Clicking[0], Clicking[1] with { Note = OtherPlace }, .. Clicking[2..]])), width, 700, (window, _) =>
    {
        NothingIsCutOff(window);
        var note = Find<TextBlock>(window, t => t.Text == OtherPlace);
        var found = Find<TextBlock>(window, t => t.Text == "button \"Shapes\"");
        Left(note).ShouldBe(Left(found));
        Top(note).ShouldBeGreaterThanOrEqualTo(Top(found) + found.Bounds.Height);
        Top(note).ShouldBeLessThan(Top(Find<TextBlock>(window, t => t.Text == "Do")));

        double Left(Visual v) => v.TranslatePoint(default, window)!.Value.X;
    });

    private const string OtherPlace = "Not the search box in the page: that would search Google for it";

    // A done step is closed, and still says that it went another way. While it runs and in the result.
    [Theory]
    [InlineData(false, 390)]
    [InlineData(true, 390)]
    [InlineData(true, 1040)]
    public Task A_step_that_needed_a_second_try(bool dark, int width) => ShowRunAsync($"5-run-detour-{width}", dark, details: true, screen =>
    {
        screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Parts = Clicked, Detour = Detour });
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, Clicking));
    }, width, 700, (window, _) => DetourShows(window));

    [Theory]
    [InlineData(false, 390)]
    [InlineData(true, 390)]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    public Task A_result_with_a_second_try(bool dark, int width) => ShowAsync($"7-result-detour-{width}", dark, app =>
    {
        var parts = Clicked.Select(p => new PastPart(p.Kind.ToString(), p.State.ToString(), p.Text)).ToList();
        app.Show(new ResultViewModel(app, new PastTest(Name, "Word", DateTimeOffset.Now, "Passed", [
            new PastStep("type \"Shapes\" into the search box", "Done", "typed", Picture(), parts) { Detour = Detour },
            new PastStep("click Shapes", "Done", "clicked", Picture(), parts),
        ], true), _vera.Session));
        return Task.CompletedTask;
    }, width, 700, window =>
    {
        DetourShows(window);
        Find<TextBlock>(window, t => t.Text == "Worth a look: step 1 didn't go as planned.").IsEffectivelyVisible.ShouldBeTrue();
    });

    private const string Detour = "Typing into field \"Search the menus and the help\" did nothing, so VERA used field \"Filter\".";

    private static void DetourShows(Window window)
    {
        NothingIsCutOff(window);
        var detour = Find<TextBlock>(window, t => t.Text == Detour);
        var step = (StepLine)detour.DataContext!;
        (step.State, step.IsOpen).ShouldBe((StepState.Done, false));
        detour.IsEffectivelyVisible.ShouldBeTrue();
        detour.Foreground.ShouldBe(window.FindResource(window.ActualThemeVariant, "WarningBrush"));
    }

    [Fact]
    public Task Only_the_current_step_shows_without_details() => ShowRunAsync("5-run-current", dark: true, details: false, screen =>
    {
        screen.Finished(FakeSession.Done(1, Plan.Steps[0], Picture()) with { Parts = Clicked });
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, Clicking));
    }, 390, 300, async (window, run) =>
    {
        void OnlyStepTwoIsOpen()
        {
            Dispatcher.UIThread.RunJobs();
            Texts(window).ShouldBe([
                "VERA", Name, "Step 2 of 3", "2. click Shapes", "Page", "Document1 - Word", "Find", "button \"Shapes\"", "Do", "Clicking…", "Check", "Did it work?",
                "See what VERA is doing", "Stop", "or press Esc",
            ], ignoreOrder: true);
            window.GetVisualDescendants().OfType<Button>().ShouldNotContain(b => b.IsEffectivelyVisible && b.Classes.Contains("row"));
            window.GetVisualDescendants().OfType<PathIcon>().ShouldNotContain(i => i.IsEffectivelyVisible && i.Classes.Contains("mark"));
            Find<PathIcon>(window, i => i.Classes.Contains("whole")).Classes.ShouldContain("running");
            SpokenRow().ShouldBe("2. click Shapes, running");
            LinesStandOut(window);
        }

        // Nothing opens or closes here, so that isn't said, and the text isn't said a second time.
        string SpokenRow()
        {
            var row = ControlAutomationPeer.CreatePeerForElement(Find<ContentControl>(window, c => c is not Button && c.Classes.Contains("row")));
            (row.IsControlElement(), row.GetAutomationControlType()).ShouldBe((true, AutomationControlType.Text));
            row.GetChildren().ShouldAllBe(c => !c.IsControlElement());
            return row.GetName();
        }

        OnlyStepTwoIsOpen();

        // What the tester does with it in the list is about the list.
        await run.Steps[1].ToggleCommand.RunAsync();
        run.Steps[1].IsOpen.ShouldBeFalse();
        OnlyStepTwoIsOpen();
        var icon = Find<PathIcon>(window, i => i.Classes.Contains("whole"));
        await FlowTests.Until(() => Find<PathIcon>(window, i => i.Classes.Contains("small") && i.Classes.Contains("running")).Opacity < 0.9);
        icon.Opacity.ShouldBe(1);

        ((ITestScreen)run).Finished(FakeSession.Done(2, Plan.Steps[1]) with { Parts = Clicked });
        Dispatcher.UIThread.RunJobs();
        SpokenRow().ShouldBe("2. click Shapes, done");

        await run.DetailsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        Texts(window).ShouldContain("3. expect the rectangle");
        Texts(window).Count(t => t == "2. click Shapes").ShouldBe(1);
        Texts(window).ShouldNotContain("Clicking…");
    });

    [Fact]
    public Task A_busy_model_is_still_said() => ShowRunAsync("5-run-busy", dark: true, details: false, screen =>
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding, Finding)), 390, 300, (window, run) =>
    {
        var step = Find<StepLines>(window, _ => true);
        var top = Top(step);

        _vera.Session.Waiting = Busy;
        run.Tick();
        Dispatcher.UIThread.RunJobs();
        Save(window, "5-run-busy-said-dark");

        IsInView(Find<TextBlock>(window, t => t.Text == Busy), window).ShouldBeTrue();
        Top(step).ShouldBe(top);
        NothingIsCutOff(window);

        _vera.Session.Waiting = null;
        run.Tick();
        Dispatcher.UIThread.RunJobs();
        Texts(window).ShouldNotContain(Busy);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task The_current_step_fits_the_small_window(bool dark) => ShowRunAsync("5-run-fits", dark, details: false, screen =>
        screen.Activity(new StepActivity(11, Twelve.Steps[10], StepPhase.Finding, Finding)), 390, 300, async (window, run) =>
    {
        ITestScreen screen = run;
        Button Stop() => Find<Button>(window, b => b.Content as string == "Stop");
        void Fits()
        {
            Dispatcher.UIThread.RunJobs();
            IsInView(Stop(), window).ShouldBeTrue();
            var step = Find<StepLines>(window, _ => true);
            IsInView(step, window).ShouldBeTrue();
            (Top(step) + step.Bounds.Height).ShouldBeLessThanOrEqualTo(Top(Stop()));
            var page = Find<ScrollViewer>(window, _ => true);
            page.Extent.Height.ShouldBeLessThanOrEqualTo(page.Viewport.Height);
            NothingIsCutOff(window);
        }

        Fits();
        var (top, height) = (Top(Find<StepLines>(window, _ => true)), Find<StepLines>(window, _ => true).Bounds.Height);
        foreach (var parts in new[] { Clicking, Clicked })
        {
            screen.Activity(new StepActivity(11, Twelve.Steps[10], StepPhase.Acting, parts));
            Fits();
            Find<StepLines>(window, _ => true).Bounds.Height.ShouldBe(height);
        }

        // Whatever VERA waits for, it is said beside "Step 11 of 12".
        foreach (var (waiting, said) in new[] { (Busy, Busy), (LimitReached, LimitSaid) })
        {
            _vera.Session.Waiting = waiting;
            run.Tick();
            Fits();
            IsInView(Find<TextBlock>(window, t => t.Text == said), window).ShouldBeTrue();
            Top(Find<StepLines>(window, _ => true)).ShouldBe(top);
        }

        Save(window, $"5-run-limit-{(dark ? "dark" : "light")}");
        _vera.Session.Waiting = null;
        run.Tick();

        // Nothing moves before the next step starts.
        screen.Finished(FakeSession.Done(11, Twelve.Steps[10]) with { Parts = Clicked });
        Fits();
        Find<StepLines>(window, _ => true).Bounds.Height.ShouldBe(height);
        Save(window, $"5-run-between-{(dark ? "dark" : "light")}");
        screen.LookingAgain();
        Fits();
        IsInView(Find<TextBlock>(window, t => t.Text == run.Activity), window).ShouldBeTrue();
        Top(Find<StepLines>(window, _ => true)).ShouldBe(top);

        // The band ends with the step, also with room to spare.
        window.Height = 400;
        Fits();
        Find<StepLines>(window, _ => true).Bounds.Height.ShouldBe(height);

        // More than there is room for, also in the real window: only the step scrolls, to the part VERA is on. What is above it and Stop stay.
        window.Height = 320;
        var page = Find<ScrollViewer>(window, _ => true);
        void Goes(PartState third, PartState fourth)
        {
            PartState[] states = [PartState.Done, PartState.Done, third, fourth];
            screen.Activity(new StepActivity(12, Twelve.Steps[11], StepPhase.Acting, [.. Clicked.Zip(states, (p, s) => p with { State = s, Text = "a text that is so long that it needs two lines" })]));
        }

        void ShowsPart(string label)
        {
            Dispatcher.UIThread.RunJobs();
            IsInView(Find<TextBlock>(window, t => t.Text == label).GetVisualParent<Grid>()!, window).ShouldBeTrue(label);
            IsInView(Stop(), window).ShouldBeTrue();
        }

        Goes(PartState.Running, PartState.Waiting);
        ShowsPart("Do");
        Save(window, $"5-run-wraps-{(dark ? "dark" : "light")}");
        foreach (var (waiting, said) in new[] { (Busy, Busy), (LimitReached, LimitSaid) })
        {
            _vera.Session.Waiting = waiting;
            run.Tick();
            ShowsPart("Do");
            TheTopIsInView(window, "Step 12 of 12", said);
        }

        Goes(PartState.Done, PartState.Running);
        ShowsPart("Check");
        TheTopIsInView(window, "Step 12 of 12", LimitSaid);
        Save(window, $"5-run-wraps-limit-{(dark ? "dark" : "light")}");

        // Only the next part moves it, not each second.
        page.Offset = default;
        run.Tick();
        Dispatcher.UIThread.RunJobs();
        page.Offset.ShouldBe(default);

        // With the details hidden again, the window gets small after the step shows.
        await run.DetailsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        await run.DetailsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        window.Height.ShouldBe(320);
        ShowsPart("Check");

        run.Stop();
        Dispatcher.UIThread.RunJobs();
        TheTopIsInView(window, "Step 12 of 12", "Stopping…");
    }, Twelve);

    [Fact]
    public Task The_list_follows_the_running_step() => ShowRunAsync("5-run-follows", dark: true, details: true, screen =>
        screen.Activity(new StepActivity(1, Twelve.Steps[0], StepPhase.Finding, Finding)), 390, 760, async (window, run) =>
    {
        ITestScreen screen = run;
        var page = Find<ScrollViewer>(window, _ => true);
        void Go(int from, int to)
        {
            for (var number = from; number <= to; number++)
            {
                screen.Finished(FakeSession.Done(number - 1, Twelve.Steps[number - 2], Picture()) with { Parts = Clicked });
                Dispatcher.UIThread.RunJobs();
                screen.Activity(new StepActivity(number, Twelve.Steps[number - 1], StepPhase.Finding, Finding));
                Dispatcher.UIThread.RunJobs();
            }
        }

        // Its whole row and parts, above the buttons.
        bool Shows(int number)
        {
            var step = Find<StepLines>(window, l => (l.DataContext as StepLine)?.Number == number);
            var top = step.TranslatePoint(default, page)!.Value.Y;
            return top >= 0 && top + step.Bounds.Height <= page.Viewport.Height;
        }

        Shows(1).ShouldBeTrue();
        page.Offset.Y.ShouldBe(0);
        window.Height = 420;
        Dispatcher.UIThread.RunJobs();
        Go(2, 10);
        Shows(10).ShouldBeTrue();
        page.Offset.Y.ShouldBeGreaterThan(0);
        IsInView(Find<Button>(window, b => b.Content as string == "Stop"), window).ShouldBeTrue();
        Save(window, "5-run-follows-10-dark");

        // What VERA waits for is said over the list, in the real window's height.
        window.Height = 560;
        Dispatcher.UIThread.RunJobs();
        page.Offset.Y.ShouldBeGreaterThan(0);
        foreach (var (waiting, said) in new[] { (Busy, Busy), (LimitReached, LimitSaid) })
        {
            _vera.Session.Waiting = waiting;
            run.Tick();
            Dispatcher.UIThread.RunJobs();
            TheTopIsInView(window, "Step 10 of 12: click the button number 10", said);
            Shows(10).ShouldBeTrue();
        }

        Save(window, "5-run-follows-10-limit-dark");
        _vera.Session.Waiting = null;
        run.Tick();
        window.Height = 420;
        Dispatcher.UIThread.RunJobs();

        // Only a new step moves the list.
        var offset = page.Offset;
        page.Offset = offset - new Vector(0, 10);
        screen.Activity(new StepActivity(10, Twelve.Steps[9], StepPhase.Acting, Clicking));
        Dispatcher.UIThread.RunJobs();
        page.Offset.ShouldBe(offset - new Vector(0, 10));

        // The tester looks at something else.
        page.Offset = default;
        Dispatcher.UIThread.RunJobs();
        Go(11, 11);
        page.Offset.ShouldBe(default);

        // Shown again, the list is at the running step.
        await run.DetailsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        await run.DetailsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        Shows(11).ShouldBeTrue();
        Go(12, 12);
        Shows(12).ShouldBeTrue();
    }, Twelve);

    [Fact]
    public Task A_step_opens_with_a_click_and_with_the_keyboard() => ShowRunAsync("5-run-opened", dark: true, details: true, screen =>
    {
        screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with { Parts = Clicked });
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, Clicking));
    }, 390, 760, (window, run) =>
    {
        // Steps 1 and 2; what happens in step 3 isn't known yet.
        var rows = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("row")).ToList();
        rows.Count.ShouldBe(2);
        var row = rows[0];
        row.Cursor!.ToString().ShouldBe("Hand");
        ToolTip.GetTip(row).ShouldBe("Show what VERA did");
        Find<ContentControl>(window, c => c is not Button && c.Classes.Contains("row")).Cursor.ShouldBeNull();

        Click(window, row);
        run.Steps[0].IsOpen.ShouldBeTrue();
        ControlAutomationPeer.CreatePeerForElement(row).GetName().ShouldBe("1. click the Insert tab, done, open");
        var spoken = window.GetVisualDescendants().OfType<Grid>().Where(g => g.IsEffectivelyVisible && g.DataContext is StepPartLine)
            .Select(ControlAutomationPeer.CreatePeerForElement).ToList();
        spoken.ShouldAllBe(p => p.IsControlElement() && p.GetAutomationControlType() == AutomationControlType.Text && p.GetChildren().All(c => !c.IsControlElement()));
        spoken.Select(p => p.GetName()).ShouldContain("Check, done: The screen changed");
        Click(window, row);
        run.Steps[0].IsOpen.ShouldBeFalse();

        row.Focus(NavigationMethod.Tab);
        foreach (var (key, open) in new[] { (PhysicalKey.Enter, true), (PhysicalKey.Enter, false), (PhysicalKey.Space, true) })
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            run.Steps[0].IsOpen.ShouldBe(open);
            row.IsFocused.ShouldBeTrue();
        }

        // Reports of the running step don't take the keyboard away.
        ((ITestScreen)run).Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Reading, Clicked));
        Dispatcher.UIThread.RunJobs();
        row.IsFocused.ShouldBeTrue();
    });

    [Fact]
    public Task Long_part_texts_wrap() => ShowRunAsync("5-run-long", dark: false, details: true, screen =>
    {
        var text = new string('W', 200);
        screen.Finished(FakeSession.Done(1, Plan.Steps[0]) with
        {
            Outcome = StepOutcome.NotDone, Message = text, Parts = [.. Clicked.Select(p => p with { Text = text })],
        });
        screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Acting, [.. Clicking.Select(p => p with { Text = text })]));
    }, 390, 760, (window, _) =>
    {
        NothingIsTooWide(window);
        Texts(window).Count(t => t == new string('W', 200)).ShouldBe(8);
    });

    [Fact]
    public Task Only_the_part_that_runs_fades() => ShowRunAsync("5-run-fades", dark: true, details: true, screen =>
        screen.Activity(new StepActivity(1, Plan.Steps[0], StepPhase.Acting, Clicking)), 390, 760, async (window, run) =>
    {
        PathIcon Icon(string size) => window.GetVisualDescendants().OfType<PathIcon>().First(i => i.Classes.Contains(size) && i.Classes.Contains("running"));
        var part = Icon("small");
        await FlowTests.Until(() => part.Opacity < 0.9);
        Icon("whole").Opacity.ShouldBe(1);

        ((ITestScreen)run).Finished(FakeSession.Done(1, Plan.Steps[0]) with { Parts = Clicked });
        await run.Steps[0].ToggleCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();

        part.Classes.ShouldNotContain("running");
        part.Opacity.ShouldBe(1);
    });

    // A question of a run is taken away on the run's thread, also after the test that asked it is over.
    [Fact]
    public Task What_another_thread_says_reaches_the_pages_on_the_windows_thread() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        var threads = new List<int>();
        app.PropertyChanged += (_, _) => threads.Add(Environment.CurrentManagedThreadId);

        var answer = await Task.Run(() =>
        {
            var asked = app.AskAsync("Go ahead?");
            app.Post(() => app.Question!.Close(Reply.Yes));
            return asked;
        });

        answer.ShouldBeTrue();
        await FlowTests.Until(() => !app.HasQuestion);
        threads.Distinct().ShouldBe([Environment.CurrentManagedThreadId]);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task A_question_over_the_run(bool dark) => ShowAsync("6-question", dark, app =>
    {
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            await screen.AskAsync("VERA is about to click button \"Delete\". Go ahead?", ct);
            return FakeSession.Passed(plan);
        };
        app.RunTest(_vera.Session, Name, Plan);
        return FlowTests.Until(() => app.HasQuestion);
    }, 390, 300);

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task A_question_with_a_name(bool dark, int width)
    {
        Task<Reply>? answer = null;
        return ShowAsync($"6-question-name-{width}", dark, app =>
        {
            app.PickApp();
            answer = app.AskAsync(Leaving(new string('a', 200)));
            return Task.CompletedTask;
        }, width, 640, window =>
        {
            var box = Find<TextBox>(window, b => b.Name == "NameBox");
            box.IsFocused.ShouldBeTrue();
            box.SelectedText.ShouldBe(box.Text);
            NothingIsTooWide(window);
            NothingIsCutOff(window);
            answer!.IsCompleted.ShouldBeFalse();
        });
    }

    // Enter keeps the steps: the safe answer has the keyboard.
    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task A_question_before_new_steps(bool dark, int width) => ShowAsync($"6-question-new-steps-{width}", dark, async app =>
    {
        await app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = Name;
        await ((WriteTestViewModel)app.Page!).MakeStepsCommand.RunAsync();
        var steps = (StepsViewModel)app.Page!;
        steps.Steps[0].Text = "click File";
        await steps.BackCommand.RunAsync();
        _ = ((WriteTestViewModel)app.Page!).MakeStepsCommand.RunAsync();
        app.HasQuestion.ShouldBeTrue();
    }, width, 640, window =>
    {
        Focused(window).ShouldBeOfType<Button>().Content.ShouldBe("Keep my steps");
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        Type(window, PhysicalKey.Enter);
        ((AppViewModel)window.DataContext!).Page.ShouldBeOfType<WriteTestViewModel>().HasStepsBefore.ShouldBeTrue();
    });

    [Theory]
    [InlineData(false, 1040)]
    [InlineData(true, 1040)]
    [InlineData(false, 420)]
    [InlineData(true, 420)]
    public Task A_question_from_another_page_names_the_test(bool dark, int width) => ShowAsync($"6-question-other-page-{width}", dark, async app =>
    {
        await app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = $"{Name} {LongName}";
        await app.SettingsCommand.RunAsync();
        _ = app.NewTestAsync();
        app.HasQuestion.ShouldBeTrue();
    }, width, 640, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        ((AppViewModel)window.DataContext!).Question!.Close(Reply.Stay);
    });

    [Theory]
    [InlineData(PhysicalKey.Enter, Reply.Yes)]
    [InlineData(PhysicalKey.Escape, Reply.Stay)]
    public Task Enter_saves_the_name_and_Esc_stays(PhysicalKey key, Reply reply) => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        app.PickApp();
        var window = Open(app);

        var question = Leaving("Rectangle");
        var answer = app.AskAsync(question);
        Dispatcher.UIThread.RunJobs();
        window.KeyTextInput("A box");
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        await FlowTests.Until(() => answer.IsCompleted);

        (await answer).ShouldBe(reply);
        question.Name.ShouldBe("A box");
        Ui.Close(window);
    });

    // The name box and the third answer of one question must not stay on for the next.
    [Fact]
    public Task A_question_with_two_answers_after_one_with_a_name_focuses_No() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        app.PickApp();
        var window = Open(app);
        var first = app.AskAsync(Leaving("Rectangle"));
        var second = app.AskAsync("Go ahead?");
        Dispatcher.UIThread.RunJobs();

        Press(window, "Don't save");
        (await first).ShouldBe(Reply.No);
        await FlowTests.Until(() => app.Question?.Text == "Go ahead?");
        Dispatcher.UIThread.RunJobs();

        Find<Button>(window, b => b.Content as string == "No").IsFocused.ShouldBeTrue();
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await FlowTests.Until(() => second.IsCompleted);
        (await second).ShouldBeFalse();
        Ui.Close(window);
    });

    private static QuestionViewModel Leaving(string name) => new("Save this test before you leave it?", "Save", "Don't save", "Stay here", name);

    [Theory]
    [InlineData(false, "passed")]
    [InlineData(true, "passed")]
    [InlineData(false, "problem")]
    [InlineData(true, "problem")]
    [InlineData(false, "unfinished")]
    [InlineData(true, "unfinished")]
    [InlineData(false, "stopped")]
    public Task Result(bool dark, string ending) => ShowAsync($"7-result-{ending}", dark, app =>
    {
        var picture = Picture();
        PastStep Step(string text, StepOutcome? outcome, string? message) => new(text, outcome?.ToString(), message, outcome is null ? null : picture);
        var first = Step("click the Insert tab", StepOutcome.Done, "clicked tab \"Insert\"");
        var test = ending switch
        {
            "passed" => new PastTest(Name, "Word", DateTimeOffset.Now, "Passed", [first, Step("expect the rectangle", StepOutcome.Done, "a rectangle is shown")], true),
            "problem" => new PastTest(Name, "Word", DateTimeOffset.Now, "Failed", [first, Step("expect the rectangle", StepOutcome.CheckFailed, "The rectangle isn't on the screen.")], true, Problem: "The rectangle isn't on the screen."),
            "stopped" => new PastTest(Name, "Word", DateTimeOffset.Now, "Inconclusive", [first, Step("expect the rectangle", null, null)], true, StoppedByTester: true),
            _ => new PastTest(Name, "Word", DateTimeOffset.Now, "Inconclusive", [first, Step("expect the rectangle", null, null)], true, Problem: "Could not reach Gemini. Check your connection and try again."),
        };
        app.Show(new ResultViewModel(app, test, _vera.Session));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(false, 1040, 720)]
    [InlineData(true, 1040, 720)]
    [InlineData(false, 420, 640)]
    [InlineData(true, 420, 640)]
    public Task A_result_with_how_it_went_before(bool dark, int width, int height) => ShowAsync($"7-result-before-{width}", dark, async app =>
    {
        _vera.Past.Save(new PastTest(Name, "Word", DateTimeOffset.Now.AddDays(-1), "Passed", [new PastStep("click the Insert tab", "Done", "done", null)], true));
        var page = new ResultViewModel(app, new PastTest(
            Name, "Word", DateTimeOffset.Now, "Failed", [
                new PastStep("click the Insert tab", "Done", "clicked tab \"Insert\"", Picture()),
                new PastStep("expect the rectangle", "CheckFailed", "The rectangle isn't on the screen.", Picture()),
            ], true, Problem: "The rectangle isn't on the screen."), _vera.Session);
        app.Show(page);
        await page.Comparing;
    }, width, height, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        var link = Find<Button>(window, b => b.IsEffectivelyVisible && Texts(b) is ["See it"]);
        IsInView(link, window).ShouldBeTrue();
        Texts(window).ShouldContain(t => t!.StartsWith("Last time (", StringComparison.Ordinal) && t.EndsWith("Now it stops at step 2. The steps have changed since.", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(false, StepOutcome.NotDone, 920)]
    [InlineData(true, StepOutcome.NotDone, 920)]
    [InlineData(false, StepOutcome.NotDone, 390)]
    [InlineData(true, StepOutcome.NotDone, 390)]
    [InlineData(false, StepOutcome.CheckFailed, 920)]
    [InlineData(true, StepOutcome.CheckFailed, 920)]
    [InlineData(false, StepOutcome.Done, 390)]
    [InlineData(true, StepOutcome.Done, 920)]
    public Task A_result_with_parts(bool dark, StepOutcome outcome, int width) => ShowAsync($"7-result-parts-{outcome.ToString().ToLowerInvariant()}-{width}", dark, app =>
    {
        const string Still = "Still on google.com, not on wikipedia.org";
        var picture = Picture();
        static PastPart Part(StepPartKind kind, PartState state, string text) => new(kind.ToString(), state.ToString(), text);
        var last = outcome switch
        {
            StepOutcome.NotDone => new PastStep("press enter", "NotDone", "VERA couldn't get to wikipedia.org. It is still on google.com.", picture, [
                Part(StepPartKind.Page, PartState.Done, "google.com"), Part(StepPartKind.Do, PartState.Done, "pressed enter"), Part(StepPartKind.Check, PartState.Failed, Still),
            ]),
            _ => new PastStep("expect the article about cats", outcome.ToString(), outcome == StepOutcome.Done ? "text \"Cat\" is shown" : "The article isn't on the screen.", picture, [
                Part(StepPartKind.Page, PartState.Done, "en.wikipedia.org"),
                Part(StepPartKind.Find, outcome == StepOutcome.Done ? PartState.Done : PartState.NotSure, outcome == StepOutcome.Done ? "text \"Cat\"" : "not found"),
                Part(StepPartKind.Check, outcome == StepOutcome.Done ? PartState.Done : PartState.Failed, outcome == StepOutcome.Done ? "It is shown" : "The article isn't on the screen."),
            ]),
        };
        app.Show(new ResultViewModel(app, new PastTest("search for cats on Wikipedia", "Chrome", DateTimeOffset.Now, outcome == StepOutcome.Done ? "Passed" : outcome == StepOutcome.CheckFailed ? "Failed" : "Inconclusive", [
            new PastStep("type \"wikipedia.org\" into the address bar", "Done", "typed into field \"address bar\"", picture, [
                Part(StepPartKind.Page, PartState.Done, "google.com"), Part(StepPartKind.Find, PartState.Done, "field \"address bar\""),
                Part(StepPartKind.Do, PartState.Done, "typed"), Part(StepPartKind.Check, PartState.NotSure, "VERA can't read this field"),
            ]),
            last,
            new PastStep("click the first picture", null, null, null),
        ], true, Problem: last.Message), _vera.Session));
        return Task.CompletedTask;
    }, width, 700, window =>
    {
        NothingIsCutOff(window);
        var list = Find<ListBox>(window, _ => true);
        var result = (ResultViewModel)((AppViewModel)window.DataContext!).Page!;
        result.Selected!.Number.ShouldBe(2);
        IsInView(Find<Grid>(window, g => g.DataContext == result.Steps[1].Parts[^1]), window).ShouldBeTrue();
        var check = Find<Grid>(window, g => g.DataContext == result.Steps[1].Parts[^1]);
        (check.TranslatePoint(new Point(0, check.Bounds.Height), list)!.Value.Y).ShouldBeLessThanOrEqualTo(list.Bounds.Height);
        var went = outcome switch { StepOutcome.Done => "done", StepOutcome.CheckFailed => "problem", _ => "couldn't be done" };

        // The list makes only the steps that are in view, and in the small window that isn't always the last one.
        list.ScrollIntoView(2);
        Dispatcher.UIThread.RunJobs();
        SpokenItems(list).ShouldBe([
            "1. type \"wikipedia.org\" into the address bar, done, closed", $"2. {result.Steps[1].Text}, {went}, open", "3. click the first picture, not run",
        ]);
        LinesStandOut(window);
        LinesStartUnderTheText(window);

        // With a click, then with the keyboard.
        list.ScrollIntoView(0);
        Dispatcher.UIThread.RunJobs();
        Click(window, Find<Button>(window, b => b.DataContext == result.Steps[0]));
        result.Selected.Number.ShouldBe(1);
        result.Steps.Select(s => s.IsOpen).ShouldBe([true, outcome != StepOutcome.Done, false]);
        SpokenItems(list)[0].ShouldBe("1. type \"wikipedia.org\" into the address bar, done, open");
        LinesStandOut(window);
        LinesStartUnderTheText(window);
        Save(window, $"7-result-parts-{outcome.ToString().ToLowerInvariant()}-{width}-first-{(dark ? "dark" : "light")}");
        foreach (var (key, step, open) in new[] { (PhysicalKey.Enter, 1, false), (PhysicalKey.Space, 1, true), (PhysicalKey.ArrowDown, 2, true), (PhysicalKey.Enter, 2, false) })
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            result.Selected.Number.ShouldBe(step);
            result.Selected.IsOpen.ShouldBe(open);
            list.IsKeyboardFocusWithin.ShouldBeTrue();
        }
    });

    [Theory]
    [InlineData("3-write", false, 1040, 720)]
    [InlineData("3-write", true, 420, 640)]
    [InlineData("4-steps", true, 1040, 720)]
    [InlineData("4-steps", false, 420, 640)]
    [InlineData("7-result", false, 1040, 720)]
    [InlineData("7-result", true, 420, 640)]
    public Task A_page_whose_test_was_saved(string page, bool dark, int width, int height) => ShowAsync($"{page}-saved-{width}", dark, async app =>
    {
        var saving = (await SavableAsync(app, page)).SaveCommand.RunAsync();
        app.Question!.Close(Reply.Yes);
        await saving;
    }, width, height, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        var save = Find<Button>(window, b => b.Content as string == "Save");
        var note = Find<TextBlock>(window, t => t.Text == $"Saved as “{Name}”. You find it under Saved tests.");
        save.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        IsInView(save, window).ShouldBeTrue();
        IsInView(note, window).ShouldBeTrue();
        Top(note).ShouldBeLessThan(Top(save));

        string[] texts = page switch
        {
            "3-write" => ["Back", "Save", "Make the steps"],
            "4-steps" => ["Back", "Save", "Run the test"],
            _ => ["Run again", "Change the steps", "Save", "See the conversation", "Test something else"],
        };
        var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && texts.Contains(b.Content as string)).ToList();
        buttons.Select(b => b.Content).ShouldBe(texts);

        // As wide as the page at most, and apart from each other: beside the one before or under it.
        var places = buttons.Select(b => new Rect(b.TranslatePoint(default, window)!.Value, b.Bounds.Size)).ToList();
        places.ShouldAllBe(p => p.Right <= width - 28);
        places.Zip(places.Skip(1)).ShouldAllBe(two => two.Second.Left >= two.First.Right + 8 || two.Second.Top >= two.First.Bottom + 8);
        Save(window, $"{page}-saved-{width}-end-{(dark ? "dark" : "light")}");
    });

    // The system's words, with a path that has no space to break at.
    [Theory]
    [InlineData("3-write", false)]
    [InlineData("4-steps", true)]
    [InlineData("7-result", false)]
    public Task A_page_whose_test_couldnt_be_saved(string page, bool dark) => ShowAsync($"{page}-not-saved-420", dark, async app =>
    {
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(Path.Combine(_vera.FolderPath, "saved"), "");
        var saving = (await SavableAsync(app, page)).SaveCommand.RunAsync();
        app.Question!.Close(Reply.Yes);
        await saving;
    }, 420, 640, window =>
    {
        NothingIsTooWide(window);
        var problem = Find<TextBlock>(window, t => t.Text?.StartsWith("VERA couldn't save the test: ", StringComparison.Ordinal) == true);
        problem.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        IsInView(problem, window).ShouldBeTrue();
        Save(window, $"{page}-not-saved-420-end-{(dark ? "dark" : "light")}");
    });

    private async Task<ISavablePage> SavableAsync(AppViewModel app, string page)
    {
        if (page == "3-write")
        {
            await app.WriteTestAsync(FakeVera.Word);
            var write = (WriteTestViewModel)app.Page!;
            write.Text = Name;
            return write;
        }

        SavablePage savable = page == "4-steps"
            ? new StepsViewModel(app, _vera.Session, Name, Plan)
            : new ResultViewModel(app, Ran(Understood) with { Sheet = null, Talk = [new TalkLine(false, Name, DateTimeOffset.Now)] }, _vera.Session);
        app.Show(savable);
        return savable;
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Conversation(bool dark) => ShowAsync("7-conversation", dark, app =>
    {
        var talk = new Conversation();
        talk.Tester(Name);
        talk.Vera("I'll use the document that is open.\n1. click the Insert tab\n2. click Shapes\n3. click Rectangle\n4. expect the rectangle in the document");
        talk.Tester("Run the test.");
        talk.Vera("VERA is about to click button \"Delete\". Go ahead?");
        talk.Tester("No.");
        talk.Vera("Found a problem. The rectangle isn't on the screen.");
        var result = new ResultViewModel(app, new PastTest(
            Name, "Word", DateTimeOffset.Now, "Failed", [new PastStep("click the Insert tab", "Done", "done", null)], true, Problem: "The rectangle isn't on the screen.", Talk: talk.Lines), session: null);
        app.Show(result);
        return result.TalkCommand.RunAsync();
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Settings(bool dark) => ShowAsync("8-settings", dark, app =>
    {
        app.PickApp();
        return app.SettingsCommand.RunAsync();
    });

    [Theory]
    [InlineData(1040, false)]
    [InlineData(1040, true)]
    [InlineData(420, false)]
    [InlineData(420, true)]
    public Task Settings_when_a_test_is_done(int width, bool dark) => ShowAsync($"8-settings-done-{width}", dark, app =>
    {
        app.PickApp();
        return app.SettingsCommand.RunAsync();
    }, width, 1300, window =>
    {
        NothingIsTooWide(window);
        NothingIsCutOff(window);
        var tell = Find<CheckBox>(window, b => Texts(b) is ["Tell me when a test is done or VERA has a question"]);
        tell.IsChecked.ShouldBe(true);

        Click(window, tell);

        _vera.Settings.Notify.ShouldBeFalse();
    });

    // The whole way with the mouse and the keyboard, as a tester does it.
    [Fact]
    public Task The_buttons_lead_from_the_app_to_the_result() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        app.PickApp();
        var window = Open(app);

        Press(window, "Word");
        await FlowTests.Until(() => app.Page is WriteTestViewModel);
        Dispatcher.UIThread.RunJobs();
        Find<TextBox>(window, b => b.Name == "What").Focus();
        window.KeyTextInput("Insert a rectangle");
        Press(window, "Make the steps");
        await FlowTests.Until(() => app.Page is StepsViewModel);
        Press(window, "Run the test");
        await FlowTests.Until(() => app.Page is ResultViewModel);

        _vera.Session.Asked.ShouldBe(["Insert a rectangle"]);
        Press(window, "Test something else");
        app.Page.ShouldBeOfType<PickAppViewModel>();
        Press(window, "Past tests");
        app.Page.ShouldBeOfType<PastTestsViewModel>().Past.ShouldHaveSingleItem();
        Press(window, "Settings");
        app.Page.ShouldBeOfType<SettingsViewModel>();
        Press(window, "VERA");
        app.Page.ShouldBeOfType<HomeViewModel>();
        Press(window, "Start testing");
        app.Page.ShouldBeOfType<PickAppViewModel>();
        Ui.Close(window);
    });

    [Fact]
    public Task While_an_app_opens_the_page_cannot_be_used() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        await app.OpenFromIconAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = Name;
        await app.OpenFromIconAsync(_vera.Running[1]);
        var window = Open(app);
        var opened = new TaskCompletionSource();
        _vera.Opening = () => opened.Task;

        Press(window, app.OfferText!);
        Press(window, "Don't save");
        await FlowTests.Until(() => _vera.Opened == 2 && !app.HasQuestion);
        Dispatcher.UIThread.RunJobs();

        Find<TextBox>(window, b => b.Name == "What").IsEffectivelyEnabled.ShouldBeFalse();
        opened.SetResult();
        await FlowTests.Until(() => !app.IsOpening);
        Dispatcher.UIThread.RunJobs();
        Find<TextBox>(window, b => b.Name == "What").IsEffectivelyEnabled.ShouldBeTrue();
        Ui.Close(window);
    });

    // Enter is pressed by habit: it must never mean yes to a risky step.
    [Theory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Escape)]
    public Task Enter_and_Esc_on_a_question_mean_no(PhysicalKey key) => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        app.PickApp();
        var window = Open(app);

        var answer = app.AskAsync("Go ahead?");
        Dispatcher.UIThread.RunJobs();
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        await FlowTests.Until(() => answer.IsCompleted);

        (await answer).ShouldBeFalse();
        Ui.Close(window);
    });

    [Fact]
    public Task With_room_the_see_through_window_is_beside_the_app() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        var goOn = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, _) =>
        {
            await goOn.Task;
            return FakeSession.Passed(plan);
        };
        app.PickApp();
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => new ScreenRect(0, 0, 1000, 700), guard);
        window.Show();

        app.RunTest(_vera.Session, Name, Plan);
        Dispatcher.UIThread.RunJobs();
        var floating = guard.Window.ShouldBeOfType<FloatingWindow>();
        floating.Position.X.ShouldBeGreaterThanOrEqualTo(1000);
        var small = floating.ClientSize.Height;

        await ((RunViewModel)app.Page!).DetailsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        floating.ClientSize.Height.ShouldBeGreaterThan(small);

        goOn.SetResult();
        await FlowTests.Until(() => app.Page is ResultViewModel);
        window.IsVisible.ShouldBeTrue();
        Ui.Close(window);
    });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public Task While_VERA_writes_the_steps_the_tester_follows_her_over_the_app(bool dark, bool works) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var app = _vera.NewApp();
        var reply = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => reply.Task;
        await app.WriteTestAsync(FakeVera.Word);
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => null, guard);
        window.Show();
        var write = (WriteTestViewModel)app.Page!;
        write.Text = Name;

        // The window opened with the page already there; a tester gets to it from the list of apps.
        app.PickApp();
        app.Show(write);
        guard.Window.ShouldBeNull();
        var making = write.MakeStepsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();

        window.IsVisible.ShouldBeFalse();
        var floating = guard.Window.ShouldBeOfType<FloatingWindow>();
        write.Working.ShouldBe("VERA is looking at Word…");
        _vera.Session.IsWriting = true;
        write.Tick();
        write.Working.ShouldBe("VERA is writing the steps…");
        Save(floating, $"9-floating-writing-{(dark ? "dark" : "light")}");

        if (works)
        {
            reply.SetResult(new StepProposal("", Plan.Steps));
        }
        else
        {
            await write.BackCommand.RunAsync(); // Stop
            reply.SetCanceled();
        }

        await making;
        Dispatcher.UIThread.RunJobs();
        guard.Window.ShouldBeNull();
        window.IsVisible.ShouldBeTrue();
        app.Page.ShouldBeOfType(works ? typeof(StepsViewModel) : typeof(WriteTestViewModel));
        Ui.Close(window);
    });

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task Over_a_full_screen_app_a_see_through_window_shows_the_test(bool dark, bool details) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        _vera.Settings = new UserSettings(ShowDetails: details);
        var app = _vera.NewApp();
        var goOn = new TaskCompletionSource();
        var picture = Picture();
        _vera.Session.Run = async (plan, screen, ct) =>
        {
            screen.Finished(FakeSession.Done(1, Plan.Steps[0], picture) with { Message = "clicked tab \"Insert\"" });
            screen.Activity(new StepActivity(2, Plan.Steps[1], StepPhase.Finding));
            await goOn.Task;
            await screen.AskAsync("VERA is about to click button \"Delete\". Go ahead?", ct);
            return FakeSession.Passed(plan);
        };
        app.PickApp();
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => new ScreenRect(0, 0, 5000, 5000), guard);
        window.Show();

        app.RunTest(_vera.Session, Name, Plan);
        await FlowTests.Until(() => (app.Page as RunViewModel)?.Steps[1].State == StepState.Running);
        Dispatcher.UIThread.RunJobs();

        window.IsVisible.ShouldBeFalse();
        var floating = guard.Window.ShouldBeOfType<FloatingWindow>();
        floating.IsVisible.ShouldBeTrue();
        floating.Mark.Width.ShouldBeGreaterThan(20);
        floating.Place.Width.ShouldBe(390);
        floating.Place.Height.ShouldBeGreaterThanOrEqualTo(300); // What The_current_step_fits_the_small_window needs.
        Save(floating, $"9-floating-{(details ? "open" : "hidden")}-{(dark ? "dark" : "light")}");

        goOn.SetResult();
        await FlowTests.Until(() => app.HasQuestion);
        Dispatcher.UIThread.RunJobs();
        Save(floating, $"9-floating-question-{(details ? "open" : "hidden")}-{(dark ? "dark" : "light")}");
        floating.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await FlowTests.Until(() => app.Page is ResultViewModel);
        Dispatcher.UIThread.RunJobs();

        guard.Window.ShouldBeNull();
        window.IsVisible.ShouldBeTrue();
        Ui.Close(window);
    });

    [Fact]
    public Task Nothing_under_a_question_can_be_changed() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        await app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)app.Page!;
        await write.ChangeCoverCommand.RunAsync();
        var window = Open(app);
        var boxes = window.GetVisualDescendants().OfType<CheckBox>().ToList();
        boxes.Count.ShouldBe(write.Covers.Count);
        boxes.ShouldContain(b => b.IsEffectivelyEnabled);

        write.Covers[0].IsTicked = false;
        Dispatcher.UIThread.RunJobs();

        app.HasQuestion.ShouldBeTrue();
        boxes.ShouldAllBe(b => !b.IsEffectivelyEnabled);
        app.Question!.Close(Reply.No);
        Ui.Close(window);
    });

    // An error nobody expected: nothing to choose, so one button, and Enter presses it.
    [Fact]
    public Task What_went_wrong_has_one_button() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        await app.StartAsync();
        var window = Open(app);

        var telling = app.TellAsync(new InvalidOperationException("The button broke."));
        Dispatcher.UIThread.RunJobs();

        var question = Find<QuestionView>(window, _ => true);
        question.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content).ShouldBe(["OK"]);
        Save(window, "12-went-wrong");
        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await telling;
        app.HasQuestion.ShouldBeFalse();
        Ui.Close(window);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Icon(bool dark) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        // Over something, as on a screen: a picture of a see-through window has black behind it.
        var window = new IconWindow { Background = dark ? Brushes.Black : Brushes.White };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"10-icon-{(dark ? "dark" : "light")}");

        window.MouseMove(new Point(24, 24));
        await FlowTests.Until(() => window.Face.Opacity > 0.999);
        Save(window, $"10-icon-over-{(dark ? "dark" : "light")}");
        Ui.Close(window);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Opened_from_the_icon(bool dark) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var theme = dark ? "dark" : "light";
        _vera.Session.Write = (_, _) => Task.FromResult(new StepProposal("Which document should the rectangle go in?", []));
        var app = _vera.NewApp();
        await app.StartAsync();
        var window = Open(app);

        await window.ToggleFromIconAsync();
        Dispatcher.UIThread.RunJobs();
        app.Page.ShouldBeOfType<PickAppViewModel>();
        Save(window, $"11-small-apps-{theme}");
        NothingIsCutOff(window);

        _vera.Front = FakeVera.Word;
        await window.ToggleFromIconAsync();
        await window.ToggleFromIconAsync();
        var write = app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text = Name;
        await write.MakeStepsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        window.ClientSize.ShouldBe(new Size(420, 640));
        Save(window, $"11-small-write-{theme}");
        NothingIsCutOff(window);

        await app.SettingsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"11-small-settings-top-{theme}");
        NothingIsCutOff(window);
        Find<CheckBox>(window, b => b.IsChecked == true && b.Content as string == "Show VERA's icon over other apps").ShouldNotBeNull();
        Find<RadioButton>(window, b => b.Content as string == "Dark").BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Save(window, $"11-small-settings-{theme}");
        Ui.Close(window);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task Past_tests_in_the_small_window(bool dark) => ShowAsync("11-small-past", dark, app =>
    {
        Past(Verdict.Passed, 5);
        Past(Verdict.Failed, 4);
        app.PickApp();
        return app.PastCommand.RunAsync();
    }, 420, 640, window =>
    {
        NothingIsCutOff(window);
        var name = Find<TextBlock>(window, t => t.Text == $"{Name} (4)");
        Top(Find<Button>(window, b => b.Content as string == "Run again")).ShouldBeGreaterThan(Top(name) + name.Bounds.Height);
        Top(Find<Button>(window, b => b.Content as string == "Delete")).ShouldBeGreaterThan(Top(name) + name.Bounds.Height);
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public Task A_result_in_the_small_window(bool dark) => ShowAsync("11-small-result", dark, app =>
    {
        var picture = Picture();
        app.Show(new ResultViewModel(app, new PastTest(Name, "Word", DateTimeOffset.Now, "Failed", [
            new PastStep("click the Insert tab", "Done", "clicked tab \"Insert\"", picture),
            new PastStep("expect the rectangle in the document", "CheckFailed", "The rectangle isn't on the screen.", picture),
        ], true, Problem: "The rectangle isn't on the screen."), _vera.Session));
        return Task.CompletedTask;
    }, 420, 640, window =>
    {
        NothingIsCutOff(window);
        var (steps, picture) = (Find<ListBox>(window, _ => true), Find<Image>(window, _ => true));
        steps.Bounds.Width.ShouldBeGreaterThan(250);
        picture.Bounds.Width.ShouldBeGreaterThan(250);
        Top(picture).ShouldBeGreaterThan(Top(steps) + steps.Bounds.Height);
    });

    // A problem at the last step that ran; the last one wasn't reached.
    private PastTest Ran(TaskSheet sheet) => new(Name, "Word", DateTimeOffset.Now, "Failed", [
        new PastStep("click the Insert tab", "Done", "clicked tab \"Insert\"", Picture()),
        new PastStep("expect the document", "Done", "the document is shown", Picture()),
        new PastStep("expect the rectangle", "CheckFailed", "The rectangle isn't on the screen.", Picture()),
        new PastStep("click Shapes", null, null, null),
    ], true, Problem: "The rectangle isn't on the screen.", Sheet: sheet);

    private static List<string> Texts(Control inside) =>
        [.. inside.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(TextOf).Where(t => t.Length > 0)];

    // What a screen reader says for each step of a result: the list has the keyboard, not what is in it.
    private static List<string> SpokenItems(ListBox list) =>
        [.. list.GetRealizedContainers().OrderBy(list.IndexFromContainer).Select(i => ControlAutomationPeer.CreatePeerForElement(i).GetName())];

    // The line beside the parts of every open step can be seen on what is behind it.
    private static void LinesStandOut(Window window)
    {
        var lines = window.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("line")).ToList();
        lines.ShouldNotBeEmpty();
        foreach (var line in lines)
        {
            var behind = Behind(line);
            Contrast(Over(((ISolidColorBrush)line.Background!).Color, line.Opacity, behind), behind).ShouldBeGreaterThanOrEqualTo(1.5);
        }
    }

    // The color seen behind a control: what is around it can be see-through, as a step's row in the list is until it is picked, down to the window.
    private static Color Behind(Visual control)
    {
        var around = control.GetVisualAncestors()
            .Select(v => v switch { Border b => b.Background, Panel p => p.Background, ContentPresenter c => c.Background, Window w => w.Background, _ => null })
            .OfType<IBrush>()

            // The window's gradient goes between two colors that are almost the same.
            .Select(b => b is IGradientBrush gradient ? gradient.GradientStops[0].Color : ((ISolidColorBrush)b).Color)
            .Reverse().ToList();
        around[0].A.ShouldBe((byte)255);
        return around.Aggregate((behind, color) => Over(color, 1, behind));
    }

    // The line beside the parts starts where the step's own text does.
    private static void LinesStartUnderTheText(Window window)
    {
        var lines = window.GetVisualDescendants().OfType<Border>().Where(b => b.IsEffectivelyVisible && b.Classes.Contains("line")).ToList();
        lines.ShouldNotBeEmpty();
        foreach (var line in lines)
        {
            var text = line.FindAncestorOfType<StepLines>()!.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Classes.Contains("body"));
            line.TranslatePoint(default, text)!.Value.X.ShouldBe(0);
        }
    }

    // While a test runs: its name, the step's number, what VERA waits for and the progress.
    private static void TheTopIsInView(Window window, string now, string said)
    {
        foreach (var text in new[] { Name, now, said })
        {
            IsInView(Find<TextBlock>(window, t => t.Text == text), window).ShouldBeTrue(text);
        }

        IsInView(Find<ProgressBar>(window, _ => true), window).ShouldBeTrue();
    }

    // What a see-through color looks like on another one.
    private static Color Over(Color color, double opacity, Color behind)
    {
        var share = opacity * color.A / 255;
        byte Mix(byte above, byte below) => (byte)Math.Round((above * share) + (below * (1 - share)));
        return Color.FromRgb(Mix(color.R, behind.R), Mix(color.G, behind.G), Mix(color.B, behind.B));
    }

    private static double Contrast(Color one, Color other)
    {
        static double Light(Color color)
        {
            static double Part(byte value) => value / 255.0 is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            return (0.2126 * Part(color.R)) + (0.7152 * Part(color.G)) + (0.0722 * Part(color.B)) + 0.05;
        }

        return Math.Max(Light(one), Light(other)) / Math.Min(Light(one), Light(other));
    }

    private static bool Says(Button button, string text) => button.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);

    // All of it: inside the window, and not scrolled away.
    private static bool IsInView(Control control, Window window) =>
        IsInside(control, window, window.ClientSize) && control.GetVisualAncestors().OfType<ScrollContentPresenter>().All(s => IsInside(control, s, s.Bounds.Size));

    private static bool IsInside(Control control, Visual outer, Size size) =>
        control.TranslatePoint(default, outer) is { X: >= 0, Y: >= 0 }
        && control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), outer) is { } end && end.X <= size.Width && end.Y <= size.Height;

    // For words too long for any line, which NothingIsCutOff doesn't allow.
    private static void NothingIsTooWide(Window window) => window.GetVisualDescendants().OfType<Control>()
        .Where(c => c is TextBlock or Button && c.IsEffectivelyVisible)
        .Where(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), window)!.Value.X > window.ClientSize.Width || (c is TextBlock t && t.TextLayout.Width > t.Bounds.Width + 1))
        .ShouldBeEmpty();

    private static double Top(Control control) => control.TranslatePoint(default, (Visual)TopLevel.GetTopLevel(control)!)!.Value.Y;

    // Past the edge, ended with "…", or a word broken in the middle.
    private static void NothingIsCutOff(Window window) => window.GetVisualDescendants().OfType<TextBlock>()
        .Where(t => t.IsEffectivelyVisible)
        .Where(t => t.TextLayout.Width > t.Bounds.Width + 1
            || t.TranslatePoint(new Point(t.TextLayout.Width, 0), window)!.Value.X > window.ClientSize.Width
            || t.TextLayout.TextLines.Any(l => l.HasCollapsed)
            || BreaksAWord(t))
        .Select(TextOf)
        .ShouldBeEmpty();

    private static bool BreaksAWord(TextBlock block)
    {
        var text = TextOf(block);
        return block.TextLayout.TextLines.Select(l => l.FirstTextSourceIndex)
            .Any(start => start > 0 && start < text.Length && char.IsLetterOrDigit(text[start - 1]) && char.IsLetterOrDigit(text[start]));
    }

    private static string TextOf(TextBlock block) => block.Inlines is { Count: > 0 } parts ? parts.Text ?? "" : block.Text ?? "";

    private static void Save(Window window, string name)
    {
        using var frame = window.CaptureRenderedFrame();
        frame.ShouldNotBeNull();
        if (Environment.GetEnvironmentVariable("VERA_UI_PICTURES") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            frame.Save(Path.Combine(folder, $"{name}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }

    private Task ShowAsync(string name, bool dark, Func<AppViewModel, Task> open, int width = 1040, int height = 720, Action<MainWindow>? check = null) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var mistakes = new Mistakes();
        var before = Logger.Sink;
        Logger.Sink = mistakes;
        try
        {
            var app = _vera.NewApp();
            var window = Open(app);
            await open(app);
            (window.Width, window.Height) = (width, height);
            Dispatcher.UIThread.RunJobs();

            Save(window, $"{name}-{(dark ? "dark" : "light")}");
            check?.Invoke(window);
            Ui.Close(window);
        }
        finally
        {
            Logger.Sink = before;
        }

        mistakes.Lines.ShouldBeEmpty();
    });

    // While a test runs, the floating window shows it: here at any size, over the window's own background.
    private Task ShowRunAsync(
        string name, bool dark, bool details, Action<ITestScreen> tell, int width, int height, Func<FloatingWindow, RunViewModel, Task> check, TestPlan? plan = null) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var mistakes = new Mistakes();
        var before = Logger.Sink;
        Logger.Sink = mistakes;
        try
        {
            _vera.Settings = new UserSettings(ShowDetails: details);
            var told = false;
            _vera.Session.Run = (_, screen, _) =>
            {
                tell(screen);
                told = true;
                return new TaskCompletionSource<TestResult>().Task;
            };
            var app = _vera.NewApp();
            app.PickApp();
            var guard = new FloatingScreen(null!);
            var window = new MainWindow(app, _ => null, guard);
            window.Show();
            app.RunTest(_vera.Session, Name, plan ?? Plan);
            await FlowTests.Until(() => told);
            var floating = guard.Window.ShouldBeOfType<FloatingWindow>();
            floating.Background = dark ? Brushes.Black : Brushes.White;
            (floating.Width, floating.Height) = (width, height);
            Dispatcher.UIThread.RunJobs();

            Save(floating, $"{name}-{(dark ? "dark" : "light")}");
            await check(floating, (RunViewModel)app.Page!);
            Ui.Close(window);
        }
        finally
        {
            Logger.Sink = before;
        }

        mistakes.Lines.ShouldBeEmpty();
    });

    private Task ShowRunAsync(string name, bool dark, bool details, Action<ITestScreen> tell, int width, int height, Action<FloatingWindow, RunViewModel> check, TestPlan? plan = null) =>
        ShowRunAsync(name, dark, details, tell, width, height, (window, run) =>
        {
            check(window, run);
            return Task.CompletedTask;
        }, plan);

    // Alt+F4 on Windows: VERA would go on clicking with no window to stop it.
    [Fact]
    public Task Closing_the_floating_window_stops_the_test() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        var stopped = false;
        _vera.Session.Run = async (plan, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => stopped = true, TaskScheduler.Default);
            return FakeSession.Passed(plan) with { StoppedByTester = true };
        };
        app.PickApp();
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => new ScreenRect(0, 0, 1000, 700), guard);
        window.Show();
        app.RunTest(_vera.Session, Name, Plan);
        Dispatcher.UIThread.RunJobs();
        var floating = guard.Window.ShouldBeOfType<FloatingWindow>();
        var asked = 0;
        app.PropertyChanged += (_, e) => asked += e.PropertyName == nameof(app.HasQuestion) && app.HasQuestion ? 1 : 0;

        // Twice, as when nothing seems to happen.
        AltF4();
        AltF4();
        app.Question.ShouldNotBeNull().Text.ShouldBe("Stop the test?");
        await PressAsync("Keep going");
        (asked, stopped, floating.IsVisible, window.IsVisible).ShouldBe((1, false, true, false));

        AltF4();
        await PressAsync("Stop");
        await FlowTests.Until(() => app.Page is ResultViewModel);
        Dispatcher.UIThread.RunJobs();
        (asked, stopped, window.IsVisible, app.HasQuestion).ShouldBe((2, true, true, false));
        Ui.Close(window);

        void AltF4() => Ui.CloseCore(floating, WindowCloseReason.WindowClosing, isProgrammatic: false, ignoreCancel: false);

        async Task PressAsync(string text)
        {
            var question = app.Question;
            Dispatcher.UIThread.RunJobs();
            Click(floating, Find<Button>(floating, b => b.Content as string == text && b.IsEffectivelyEnabled));
            await FlowTests.Until(() => app.Question != question);
        }
    });

    // It has nothing to lose there: the text stays.
    [Fact]
    public Task Closing_the_floating_window_stops_the_writing_at_once() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        _vera.Session.Write = (_, ct) => new TaskCompletionSource<StepProposal>().Task.WaitAsync(ct);
        await app.WriteTestAsync(FakeVera.Word);
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => null, guard);
        window.Show();
        var write = (WriteTestViewModel)app.Page!;
        write.Text = Name;
        app.PickApp();
        app.Show(write);
        var making = write.MakeStepsCommand.RunAsync();

        Ui.CloseCore(guard.Window.ShouldBeOfType<FloatingWindow>(), WindowCloseReason.WindowClosing, isProgrammatic: false, ignoreCancel: false);
        app.HasQuestion.ShouldBeFalse();
        await making;
        Dispatcher.UIThread.RunJobs();

        (app.Page == write, write.Text, window.IsVisible, guard.Window is null).ShouldBe((true, Name, true, true));
        Ui.Close(window);
    });

    // The window over the app is small, and all of the question has to be in it.
    [Theory]
    [InlineData("run", false)]
    [InlineData("run", true)]
    [InlineData("writing", false)]
    [InlineData("writing", true)]
    [InlineData("small", false)]
    [InlineData("small", true)]
    public Task The_questions_before_VERA_closes(string where, bool dark) => Ui.RunAsync(async () =>
    {
        Avalonia.Application.Current!.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var app = _vera.NewApp();
        _vera.Session.Write = (_, ct) => new TaskCompletionSource<StepProposal>().Task.WaitAsync(ct);
        _vera.Session.Run = (_, _, _) => new TaskCompletionSource<TestResult>().Task;
        app.PickApp();
        var guard = new FloatingScreen(null!);
        var window = new MainWindow(app, _ => new ScreenRect(0, 0, 5000, 5000), guard);
        window.Show();
        (window.Width, window.Height) = (420, 640);
        await app.WriteTestAsync(FakeVera.Word);
        ((WriteTestViewModel)app.Page!).Text = Name;
        if (where == "run")
        {
            app.RunTest(_vera.Session, Name, Plan);
        }
        else if (where == "writing")
        {
            _ = ((WriteTestViewModel)app.Page!).MakeStepsCommand.RunAsync();
        }

        window.Close();
        Dispatcher.UIThread.RunJobs();

        app.HasQuestion.ShouldBeTrue();
        var shown = (Window?)(guard.Window as FloatingWindow) ?? window;
        Save(shown, $"12-close-{where}-{(dark ? "dark" : "light")}");
        NothingIsCutOff(shown);
        var question = Find<QuestionView>(shown, _ => true);
        foreach (var part in question.GetVisualDescendants().OfType<Control>().Where(c => c is TextBlock or Button or TextBox && c.IsEffectivelyVisible))
        {
            var top = part.TranslatePoint(default, shown)!.Value.Y;
            top.ShouldBeGreaterThan(0);
            (top + part.Bounds.Height).ShouldBeLessThan(shown.ClientSize.Height);
        }

        Ui.Close(window);
    });

    [Fact]
    public Task After_a_test_the_window_is_where_the_tester_left_it() => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        app.PickApp();
        var window = Open(app);
        window.Position = new PixelPoint(37, 51);

        app.RunTest(_vera.Session, Name, Plan);
        await FlowTests.Until(() => app.Page is ResultViewModel);
        Dispatcher.UIThread.RunJobs();

        window.IsVisible.ShouldBeTrue();
        window.Position.ShouldBe(new PixelPoint(37, 51));
        Ui.Close(window);
    });

    private static MainWindow Open(AppViewModel app, ScreenRect? place = null)
    {
        var window = new MainWindow(app, _ => place);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static readonly string[] Thirty = [.. Enumerable.Range(1, 30).Select(i => $"click {i}")];

    // Higher than the small window.
    private static readonly string Tall = $"click {string.Join(' ', Enumerable.Repeat("the very long name of a button", 50))}";

    /// <summary>The steps page in the small window, for what a drag does.</summary>
    private Task DragAsync(string[] lines, Func<MainWindow, StepsView, StepsViewModel, Task> check) => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        var window = Open(app);
        (window.Width, window.Height) = (420, 640);
        app.Show(new StepsViewModel(app, _vera.Session, Name, Plan with { Steps = FakeSession.Steps(lines) }));
        Dispatcher.UIThread.RunJobs();
        await check(window, Find<StepsView>(window, _ => true), Shown(window));
        Ui.Close(window);
    });

    private static ScrollViewer Scroller(StepsView view) => view.GetVisualDescendants().OfType<ScrollViewer>().First();

    private static async Task SaveAsync(AppViewModel app, StepsViewModel steps)
    {
        var saving = steps.SaveCommand.RunAsync();
        app.Question!.Close(Reply.Yes);
        await saving;
        steps.SavedNote.ShouldNotBeNull();
        Dispatcher.UIThread.RunJobs();
    }

    // Time for the page's own timer, which ticks as often.
    private static async Task TicksAsync(int count)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        timer.Tick += (_, _) => count--;
        timer.Start();
        await FlowTests.Until(() => count <= 0);
        timer.Stop();
    }

    // Step 1 under step 3, and still held.
    private static (Point From, Point To) DragDown(MainWindow window)
    {
        var from = Middle(window, Number(window, "1."));
        var to = new Point(from.X, Middle(window, Number(window, "3.")).Y + 5);
        window.MouseDown(from, MouseButton.Left);
        Drag(window, from, to);
        return (from, to);
    }

    private Task OpenSteps(AppViewModel app)
    {
        app.Show(new StepsViewModel(app, _vera.Session, Name, Plan));
        return Task.CompletedTask;
    }

    private static StepsViewModel Shown(MainWindow window) => (StepsViewModel)((AppViewModel)window.DataContext!).Page!;

    private static TextBlock Number(MainWindow window, string number) => Find<TextBlock>(window, t => t.Text == number);

    private static Point Middle(Window window, Control control) => control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    // In small moves, as a hand does.
    private static void Drag(Window window, Point from, Point to)
    {
        for (var i = 1; i <= 10; i++)
        {
            window.MouseMove(from + ((to - from) * (i / 10.0)), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Key(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.Alt);
        window.KeyReleaseQwerty(key, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
    }

    private static StepRow? FocusedStep(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        return (window.FocusManager!.GetFocusedElement() as TextBox)?.DataContext as StepRow;
    }

    private static List<MenuItem> OpenMenu(MainWindow window, int row)
    {
        Dispatcher.UIThread.RunJobs();
        var button = window.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetName(b) == "Move or copy this step")
            .OrderBy(b => Middle(window, b).Y).ElementAt(row);
        Click(window, button);
        var menu = (MenuFlyout)button.Flyout!;
        menu.IsOpen.ShouldBeTrue();
        return [.. menu.Items.OfType<MenuItem>()];
    }

    private static void Choose(MenuItem item)
    {
        var menu = TopLevel.GetTopLevel(item)!;
        var middle = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), menu)!.Value;
        menu.MouseDown(middle, MouseButton.Left);
        menu.MouseUp(middle, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        // Also when its row has moved away from under it.
        menu.IsVisible.ShouldBeFalse();
    }

    private static void SaveMenu(MenuItem item, string name)
    {
        var menu = TopLevel.GetTopLevel(item)!;
        using var frame = menu.CaptureRenderedFrame();
        if (frame is not null && Environment.GetEnvironmentVariable("VERA_UI_PICTURES") is { Length: > 0 } folder)
        {
            frame.Save(Path.Combine(folder, $"{name}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
    }

    private static T Find<T>(Window window, Func<T, bool> which)
        where T : Control => window.GetVisualDescendants().OfType<T>().Where(c => c.IsEffectivelyVisible).First(which);

    private static void Press(MainWindow window, string text)
    {
        Dispatcher.UIThread.RunJobs();
        Click(window, Find<Button>(window, b => b.Content as string == text || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text)));
    }

    private static void Click(Window window, Button button)
    {
        // Here a tip is a window that takes the keyboard from this one, which it never does on a real screen.
        ToolTip.SetServiceEnabled(button, false);
        button.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var middle = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static readonly string LongName = string.Join(' ', Enumerable.Repeat("rectangle", 20)) + "s";

    /// <summary>A draft, one with a very long name, one that ran, and one with nothing but its text.</summary>
    private void KeepSaved()
    {
        var now = DateTimeOffset.Now;
        LongName.Length.ShouldBe(200);
        _vera.Saved.Save(new SavedTest("", "Word", now.AddDays(-3), "Insert a circle") { IsDraft = true });
        _vera.Saved.Save(new SavedTest(LongName, "opera.exe", now.AddHours(-1), "Look for cats") { Steps = ["click the search field"] });
        var ran = _vera.Saved.Save(new SavedTest(Name, "Word", now.AddDays(-1), Name) { Steps = ["click the Insert tab", "click Shapes", "expect the rectangle"] });
        _vera.Saved.Save(new SavedTest("Insert a line", "Word", now.AddDays(-2), "Insert a line"));
        _vera.Past.Save(new PastTest(Name, "Word", now, nameof(Verdict.Passed), [new PastStep("click the Insert tab", "Done", null, null)], true) { SavedId = ran.Id });
    }

    /// <summary>Seven of them: one with a name given and a star, one with a very long name, one of another app, and every ending.</summary>
    private void KeepPast()
    {
        var now = DateTimeOffset.Now;
        Past(Verdict.Passed, 1);
        Past(Verdict.Failed, 2);
        Past(Verdict.Inconclusive, 3);
        Past(Verdict.Inconclusive, 4, stopped: true);
        _vera.Past.Save(new PastTest(Name, "Word", now.AddHours(-5), nameof(Verdict.Passed), [], true) { Title = "The box", Starred = true });
        _vera.Past.Save(new PastTest(LongName, "Word", now.AddHours(-6), nameof(Verdict.Passed), [], true));
        _vera.Past.Save(new PastTest("Look for cats", "opera.exe", now.AddHours(-7), nameof(Verdict.Passed), [], true) { Starred = true });
    }

    // Newest first, so "Test 1" is at the top.
    private void KeepManyPast()
    {
        for (var i = 1; i <= 120; i++)
        {
            var name = i % 7 == 4 ? $"Test {i} {LongName}" : $"Test {i}";
            _vera.Past.Save(new PastTest(name, "Word", DateTimeOffset.Now.AddMinutes(-i), nameof(Verdict.Passed), [new PastStep("click Insert", "Done", null, null)], true));
        }
    }

    // Which of the many the control is on.
    private static int Number(Control control) =>
        int.Parse(control.DataContext.ShouldBeOfType<SavedRow>().Name.Split(' ')[1], CultureInfo.InvariantCulture);

    // Newest first, so "Test 1" is at the top.
    private void KeepMany()
    {
        for (var i = 1; i <= 300; i++)
        {
            // Rows of different heights.
            var name = i % 7 == 4 ? $"Test {i} {LongName}" : $"Test {i}";
            _vera.Saved.Save(new SavedTest(name, "Word", DateTimeOffset.Now.AddMinutes(-i), "Insert a table"));
        }
    }

    private static Control Focused(Window window) => (Control)window.FocusManager!.GetFocusedElement()!;

    private static void Type(Window window, PhysicalKey key, RawInputModifiers held = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, held);
        window.KeyReleaseQwerty(key, held);
        Dispatcher.UIThread.RunJobs();
    }

    // The names on the page with the saved tests.
    private static List<string> Shows(Window window) =>
        [.. window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Classes.Contains("name")).OrderBy(t => Top(t)).Select(TextOf)];

    private void Past(Verdict verdict, int hoursAgo, bool stopped = false) => _vera.Past.Save(new PastTest(
        $"{Name} ({hoursAgo})", "Word", DateTimeOffset.Now.AddHours(-hoursAgo), verdict.ToString(), [new PastStep("click Insert", "Done", "done", null)], true, stopped));

    // A made-up app with a red box, as VERA saves it.
    private string Picture()
    {
        using var bitmap = new SKBitmap(900, 560);
        using var canvas = new SKCanvas(bitmap);
        using var blue = new SKPaint { Color = new SKColor(0x2B, 0x57, 0x9A) };
        using var red = new SKPaint { Color = SKColors.Red, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
        canvas.Clear(SKColors.White);
        canvas.DrawRect(0, 0, 900, 70, blue);
        canvas.DrawRect(120, 20, 90, 36, red);
        Directory.CreateDirectory(_vera.FolderPath);
        var path = Path.Combine(_vera.FolderPath, "step.png");
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    /// <summary>A binding that points nowhere only shows up in Avalonia's log.</summary>
    private sealed class Mistakes : ILogSink
    {
        public List<string> Lines { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) => level >= LogEventLevel.Warning && area == LogArea.Binding;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Lines.Add(messageTemplate);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            Lines.Add($"{messageTemplate} {string.Join(" | ", propertyValues)}");
    }
}
