using Vera.Application;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>Saves what a page shows as one file to share, and says what came of it.</summary>
/// <param name="name">What the file is about, and when that ran.</param>
/// <param name="read">The tests in it, and those of a row that didn't run. Not called on the window's thread.</param>
public sealed class ReportViewModel(
    AppViewModel app, Func<(string About, DateTimeOffset When)> name, Func<(IReadOnlyList<PastTest> Ran, IReadOnlyList<(string Name, string Why)> NotRun)> read) : ObservableObject
{
    private string? _path;
    private string? _problem;
    private bool _isSaving;

    /// <summary>That the report is being saved, or is; null before that.</summary>
    public string? Notice => _isSaving ? "Saving the report…"
        : _path is null ? null
        : "The report is saved. Look at its pictures before you send it: they show what was on the screen.";

    /// <summary>Why it couldn't be saved or opened; null when it could.</summary>
    public string? Problem => _problem;

    /// <summary>There is something to say.</summary>
    public bool HasNews => (Notice ?? Problem) is not null;

    /// <summary>Only a web page: with another ending the computer could run the file, and its text comes from the tested app.</summary>
    public bool CanOpen => Path.GetExtension(_path)?.ToUpperInvariant() is ".HTML" or ".HTM";

    public Command SaveCommand => field ??= new Command(SaveAsync);

    public Command OpenCommand => field ??= new Command(OpenAsync);

    private async Task SaveAsync()
    {
        try
        {
            var (about, when) = name();
            if (app.PickReportFile is not { } pick || await pick(Words.ReportFile(about, when)) is not { } path)
            {
                return;
            }

            Say(null, null, isSaving: true);
            await OnOwnThread(() =>
            {
                var (ran, notRun) = read();
                TestReport.Save(path, ran, notRun, app.Closing);
            });
            Say(path, null);
        }
        catch (OperationCanceledException) when (app.Closing.IsCancellationRequested)
        {
            // VERA closes: there is nobody to tell.
            Say(null, null);
        }
#pragma warning disable CA1031 // Whatever it is, the tester has to know that there is no report.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Say(null, $"VERA couldn't save the report: {e.Message}");
        }
    }

    private async Task OpenAsync()
    {
        try
        {
            if (_path is { } path && app.OpenFile is { } open)
            {
                await open(path);
                Say(path, null);
            }
        }
#pragma warning disable CA1031 // Whatever it is, the tester has to know why nothing opens.
        catch (Exception e)
#pragma warning restore CA1031
        {
            Say(_path, $"VERA couldn't open the report: {e.Message}");
        }
    }

    // The page can be left by now, and is on the screen again later.
    private void Say(string? path, string? problem, bool isSaving = false) => app.Post(() =>
    {
        (_path, _problem, _isSaving) = (path, problem, isSaving);
        Raise(nameof(Notice));
        Raise(nameof(Problem));
        Raise(nameof(HasNews));
        Raise(nameof(CanOpen));
    });

    // The process waits for this thread, which stops soon when VERA closes. A pool's would end in the middle and leave the temporary file.
    private static Task OnOwnThread(Action work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                work();
                done.SetResult();
            }
#pragma warning disable CA1031 // It is thrown where the work is waited for.
            catch (Exception e)
#pragma warning restore CA1031
            {
                done.SetException(e);
            }
        })
        { Name = "Report" }.Start();
        return done.Task;
    }
}
