using Avalonia.Threading;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

/// <summary>A result, or a row of them, as one file to share.</summary>
public sealed class ReportTests : IDisposable
{
    private const string IsSaved = "The report is saved. Look at its pictures before you send it: they show what was on the screen.";

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;
    private readonly string _path;

    // The names the tester was asked about.
    private readonly List<string> _asked = [];

    public ReportTests()
    {
        _app = _vera.NewApp();
        _app.PickReportFile = name =>
        {
            _asked.Add(name);
            return Task.FromResult<string?>(_path);
        };
        _path = Path.Combine(Directory.CreateDirectory(Path.Combine(_vera.FolderPath, "reports")).FullName, "mine.html");
    }

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task The_result_of_a_test_is_saved()
    {
        var result = await RunAsync();
        result.Report.Notice.ShouldBeNull();

        await result.Report.SaveCommand.RunAsync();

        _asked.ShouldBe([$"VERA Insert a rectangle {DateTimeOffset.Now:yyyy-MM-dd}.html"]);
        (result.Report.Notice, result.Report.Problem).ShouldBe((IsSaved, null));
        File.ReadAllText(_path).ShouldContain("1. click Insert");
        Files().ShouldBe([_path]);

        // Again, over the same file.
        await result.Report.SaveCommand.RunAsync();
        (result.Report.Notice, result.Report.Problem).ShouldBe((IsSaved, null));
        Files().ShouldBe([_path]);
    }

    [Fact]
    public async Task A_name_given_in_the_past_tests_meanwhile_is_in_it()
    {
        var result = await RunAsync();
        _vera.Past.Update(_vera.Past.List().ShouldHaveSingleItem() with { Title = "The blue one", Named = true });

        await result.Report.SaveCommand.RunAsync();

        _asked.ShouldHaveSingleItem().ShouldStartWith("VERA The blue one ");
        File.ReadAllText(_path).ShouldContain("The blue one");
    }

    [Fact]
    public async Task A_tester_who_changes_their_mind_gets_no_file()
    {
        var result = await RunAsync();
        _app.PickReportFile = _ => Task.FromResult<string?>(null);

        await result.Report.SaveCommand.RunAsync();

        (result.Report.Notice, result.Report.Problem).ShouldBe((null, null));
        Files().ShouldBeEmpty();
        result.Report.SaveCommand.CanExecute().ShouldBeTrue();
    }

    [Fact]
    public async Task A_report_that_cant_be_saved_is_said()
    {
        var result = await RunAsync();
        await result.Report.SaveCommand.RunAsync();

        // A folder has the name.
        var taken = Directory.CreateDirectory(_path + ".d").FullName;
        _app.PickReportFile = _ => Task.FromResult<string?>(taken);
        await result.Report.SaveCommand.RunAsync();

        result.Report.Notice.ShouldBeNull();
        result.Report.Problem.ShouldNotBeNull().ShouldStartWith("VERA couldn't save the report: ");
        Files().ShouldBe([_path]);

        // So is a dialog that fails.
        _app.PickReportFile = _ => throw new IOException("no dialog");
        await result.Report.SaveCommand.RunAsync();
        result.Report.Problem.ShouldBe("VERA couldn't save the report: no dialog");

        _app.PickReportFile = _ => Task.FromResult<string?>(_path);
        await result.Report.SaveCommand.RunAsync();
        (result.Report.Notice, result.Report.Problem).ShouldBe((IsSaved, null));
    }

    [Fact]
    public async Task The_page_can_be_left_while_it_is_saved()
    {
        var result = await RunAsync();
        var picked = new TaskCompletionSource<string?>();
        _app.PickReportFile = _ => picked.Task;

        var saving = result.Report.SaveCommand.RunAsync();
        result.Report.SaveCommand.CanExecute().ShouldBeFalse();
        await _app.SettingsCommand.RunAsync();
        picked.SetResult(_path);
        await saving;

        File.Exists(_path).ShouldBeTrue();
        result.Report.SaveCommand.CanExecute().ShouldBeTrue();
        await _app.TestCommand.RunAsync();
        _app.Page.ShouldBe(result);
        result.Report.Notice.ShouldBe(IsSaved);
    }

    [Fact]
    public async Task The_page_says_that_it_is_being_saved()
    {
        string? meanwhile = null;
        var canOpen = true;
        ReportViewModel report = null!;
        report = new ReportViewModel(_app, () => ("x", DateTimeOffset.Now), () =>
        {
            (meanwhile, canOpen) = (report.Notice, report.CanOpen);
            return ([], []);
        });

        await report.SaveCommand.RunAsync();

        (meanwhile, canOpen).ShouldBe(("Saving the report…", false));
        report.Notice.ShouldBe(IsSaved);
    }

    [Fact]
    public async Task Closing_VERA_stops_the_writing()
    {
        File.WriteAllText(_path, "old");
        var report = new ReportViewModel(_app, () => ("x", DateTimeOffset.Now), () =>
        {
            _app.StopReports();
            return ([], []);
        });

        await report.SaveCommand.RunAsync();

        (report.Notice, report.Problem).ShouldBe((null, null));
        File.ReadAllText(_path).ShouldBe("old");
        Files().ShouldBe([_path]);
    }

    [Fact]
    public Task The_window_stops_the_writing_when_it_closes() => Ui.RunAsync(async () =>
    {
        var window = new MainWindow(_app, _ => null);
        await _app.StartAsync();
        window.Show();
        _app.Closing.IsCancellationRequested.ShouldBeFalse();

        Ui.Close(window);
        Dispatcher.UIThread.RunJobs();

        _app.Closing.IsCancellationRequested.ShouldBeTrue();
    });

    // A pool's thread ends with VERA in the middle of the file, and leaves the temporary one behind.
    [Fact]
    public async Task It_is_written_on_a_thread_VERA_waits_for()
    {
        (int Id, bool IsPool, bool EndsWithVera)? writer = null;
        var report = new ReportViewModel(_app, () => ("x", DateTimeOffset.Now), () =>
        {
            var thread = Thread.CurrentThread;
            writer = (thread.ManagedThreadId, thread.IsThreadPoolThread, thread.IsBackground);
            return ([], []);
        });
        var mine = Environment.CurrentManagedThreadId;

        await report.SaveCommand.RunAsync();

        var (id, isPool, endsWithVera) = writer.ShouldNotBeNull();
        id.ShouldNotBe(mine);
        (isPool, endsWithVera).ShouldBe((false, false));
    }

    [Fact]
    public async Task A_row_is_one_report_with_those_that_didnt_run()
    {
        var one = Keep("One", "Word", "click 1");
        var closed = Keep("Two", "Excel", "click 2");
        var broken = Keep("Three", "Word", "click 3");
        _vera.Session.Run = (plan, _, _) => Task.FromResult(FakeSession.Passed(plan) with { Verdict = _vera.Session.Plans.Count == 1 ? Verdict.Passed : Verdict.Failed });
        await _app.RunRowAsync([one, closed, broken]);

        var row = _app.Page.ShouldBeOfType<SeriesViewModel>();
        await row.Report.SaveCommand.RunAsync();

        _asked.ShouldBe([$"VERA 3 tests {DateTimeOffset.Now:yyyy-MM-dd}.html"]);
        row.Report.Notice.ShouldBe(IsSaved);
        var html = File.ReadAllText(_path);
        html.ShouldContain($">{row.Headline}</h1>");
        html.ShouldContain("1. click 1");
        html.ShouldContain("1. click 3");
        html.ShouldNotContain("1. click 2");
        html.ShouldContain("Excel isn&#39;t open.");
    }

    // There is no run of it, but it isn't one that didn't run either.
    [Fact]
    public void A_test_VERA_couldnt_finish_with_is_in_the_report()
    {
        var row = SeriesRow.Broken(Keep("One", "Word", "click 1"), "It broke.");

        row.NotRun.ShouldBeNull();
        var ran = row.Ran.ShouldNotBeNull();
        (ran.Shown, ran.Name, ran.App, EndingOf.Test(ran)).ShouldBe(("One", "One's task", "Word", Ending.Unfinished));
        EndingOf.Details(ran).ShouldStartWith("It broke.");
        (row.Ending, row.Details).ShouldBe((Ending.Unfinished, "Word · It broke."));
    }

    [Fact]
    public async Task Open_it_opens_the_file_that_was_saved()
    {
        var opened = new List<string>();
        _app.OpenFile = path =>
        {
            opened.Add(path);
            return Task.CompletedTask;
        };
        var report = (await RunAsync()).Report;
        await report.SaveCommand.RunAsync();
        report.CanOpen.ShouldBeTrue();

        await report.OpenCommand.RunAsync();

        opened.ShouldBe([_path]);
        report.Problem.ShouldBeNull();

        _app.OpenFile = _ => throw new FileNotFoundException("It isn't there any more.");
        await report.OpenCommand.RunAsync();
        report.Problem.ShouldBe("VERA couldn't open the report: It isn't there any more.");
    }

    // Its text comes from the tested app, and another ending is another program, or a program itself.
    [Theory]
    [InlineData("mine.HTM", true)]
    [InlineData("mine.cmd", false)]
    [InlineData("mine", false)]
    public async Task Only_a_web_page_is_opened(string name, bool opens)
    {
        var report = (await RunAsync()).Report;
        _app.PickReportFile = _ => Task.FromResult<string?>(Path.Combine(Path.GetDirectoryName(_path)!, name));

        await report.SaveCommand.RunAsync();

        report.Notice.ShouldBe(IsSaved);
        report.CanOpen.ShouldBe(opens);
    }

    [Theory]
    [InlineData("Insert a rectangle", "VERA Insert a rectangle 2026-12-23.html")]
    [InlineData("Is C:/a\\b ok?\r\n\"yes\" <or> no|*", "VERA Is C a b ok yes or no 2026-12-23.html")]
    [InlineData("a\0b\u2028c", "VERA a b c 2026-12-23.html")]
    [InlineData("?:\n", "VERA 2026-12-23.html")]
    [InlineData("Version 1.0.", "VERA Version 1.0. 2026-12-23.html")]
    public void The_name_fits_every_computer(string about, string name) =>
        Words.ReportFile(about, new DateTimeOffset(2026, 12, 23, 23, 59, 0, TimeSpan.FromHours(2))).ShouldBe(name);

    // An attribute can't hold it.
    [Fact]
    public void Half_a_sign_is_not_in_the_name() =>
        Words.ReportFile("a\ud800b", new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero)).ShouldBe("VERA a b 2026-12-23.html");

    [Fact]
    public void A_long_name_is_cut_to_eighty()
    {
        var name = Words.ReportFile(new string('x', 2000), new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero));

        name.Length.ShouldBe(80);
        name.ShouldEndWith("x… 2026-12-23.html");
    }

    // Only the start is known here: the file isn't opened.
    [Fact]
    public void The_file_is_opened_without_a_command_line()
    {
        const string Odd = "/a b/100% \"x\" & calc.html";

        var start = MainWindow.OpenerOf(Odd);

        if (OperatingSystem.IsWindows())
        {
            (start.FileName, start.Arguments, start.UseShellExecute).ShouldBe((Odd, "", true));
        }
        else
        {
            (start.FileName, start.Arguments, start.UseShellExecute).ShouldBe(("/usr/bin/open", "", false));
            start.ArgumentList.ShouldBe([Odd]);
        }
    }

    private async Task<ResultViewModel> RunAsync()
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = _app.Page.ShouldBeOfType<WriteTestViewModel>();
        write.Text = "Insert a rectangle";
        await write.MakeStepsCommand.RunAsync();
        var steps = _app.Page.ShouldBeOfType<StepsViewModel>();
        await FlowTests.RunToEndAsync(_app, steps.RunCommand.RunAsync);
        return _app.Page.ShouldBeOfType<ResultViewModel>();
    }

    private SavedTest Keep(string name, string app, params string[] steps) =>
        _vera.Saved.Save(new SavedTest(name, app, DateTimeOffset.Now, $"{name}'s task") { Steps = steps });

    private string[] Files() => Directory.GetFiles(Path.GetDirectoryName(_path)!);
}
