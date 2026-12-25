using System.Collections.Concurrent;

using Avalonia.Threading;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Llm;
using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>A made-up VERA: no app is touched and no model is asked.</summary>
internal sealed class FakeVera : IVera, IDisposable
{
    public static readonly ConfiguredModel Local = new("local", "Ollama", "Local", "m", false, "");
    public static readonly ConfiguredModel Gemini = new("gemini", "Gemini", "Gemini", "g", true, "gemini");
    public static readonly RunningAppInfo Word = new(7, "Word", "Document1");

    private readonly string _folder;
    private readonly bool _isShared;
    private readonly List<AppViewModel> _apps = [];

    // Every result shown so far. Not a list: a run can end on another thread than the test's.
    private readonly ConcurrentBag<ResultViewModel> _results = [];

    /// <param name="folder">Of another one, which deletes it, as when two windows of VERA are open; null for its own.</param>
    public FakeVera(string? folder = null)
    {
        _isShared = folder is not null;
        _folder = folder ?? Path.Combine(Path.GetTempPath(), "vera-desktop-tests", Guid.NewGuid().ToString("N"));
        (Past, Saved) = (new PastTests(Path.Combine(_folder, "tests")), new SavedTests(Path.Combine(_folder, "saved")));
    }

    public IReadOnlyList<ConfiguredModel> Models { get; } = [Gemini, Local];

    public ConfiguredModel Model => Models.FirstOrDefault(m => m.ProfileName == Settings.SelectedProfile) ?? Models[0];

    public UserSettings Settings { get; set; } = new();

    public RiskRules Rules => RiskRules.Default;

    public bool MayUncover { get; set; } = true;

    public bool IsOwnApp { get; set; }

    public bool Restarted { get; private set; }

    public void Restart() => Restarted = true;

    public PastTests Past { get; }

    public SavedTests Saved { get; }

    public bool CanSaveKey { get; set; } = true;

    public string KeyVariable => "VERA_GEMINI_API_KEY";

    public List<PermissionInfo> Missing { get; } = [];

    public List<RunningAppInfo> Running { get; } = [Word, new(8, "opera.exe", "Cats")];

    public ConnectionStatus Status { get; set; } = new(ConnectionStatusKind.Connected, "");

    public string? SavedKey { get; private set; }

    public CoverKinds Kinds { get; set; } = CoverKinds.Default;

    public FakeSession Session { get; } = new(Word);

    /// <summary>Of another app than <see cref="Session"/>'s, e.g. Word started again.</summary>
    public FakeSession? Reopened { get; private set; }

    /// <summary>Presses Esc; null while nobody watches it.</summary>
    public Action? Esc { get; private set; }

    public bool EscAllowed { get; set; } = true;

    public string FolderPath => _folder;

    public AppViewModel NewApp()
    {
        // A test with a window: what VERA does on another thread must change the pages on the window's, as in the real app. Such a thread can still work when
        // the test is over, and would otherwise take Avalonia's one window thread from the next test.
        var window = SynchronizationContext.Current is AvaloniaSynchronizationContext ? Dispatcher.CurrentDispatcher : null;
        var app = new AppViewModel(this, new ThemeViewModel(new ThemeSettings(Path.Combine(_folder, "theme.json"))), post: a =>
        {
            if (window?.CheckAccess() ?? true)
            {
                a();
            }
            else
            {
                window.Post(a);
            }
        });
        app.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(app.Page) && app.Page is ResultViewModel result)
            {
                _results.Add(result);
            }
        };
        _apps.Add(app);
        return app;
    }

    public IReadOnlyList<PermissionInfo> Permissions() => Missing;

    public IReadOnlyList<RunningAppInfo> Apps() => Running;

    /// <summary>What <see cref="InFront"/> says.</summary>
    public RunningAppInfo? Front { get; set; }

    public RunningAppInfo? InFront() => Front;

    /// <summary>How often <see cref="NoteFront"/> was called.</summary>
    public int Noted { get; private set; }

    public void NoteFront() => Noted++;

    public Task ChangeAsync(Func<UserSettings, UserSettings> change)
    {
        Settings = change(Settings);
        return Task.CompletedTask;
    }

    public Task<ConnectionStatus> CheckModelAsync(CancellationToken ct) => Check?.Invoke() ?? Task.FromResult(Status);

    /// <summary>In place of <see cref="Status"/>, for an answer that takes a while.</summary>
    public Func<Task<ConnectionStatus>>? Check { get; set; }

    public Task SaveKeyAsync(string key)
    {
        SavedKey = key;
        return Task.CompletedTask;
    }

    public Task<CoverKinds?> CoveredAsync(string app) => Task.FromResult<CoverKinds?>(Model.NeedsApiKey ? Kinds : null);

    public Task CoverAsync(string app, CoverKinds kinds)
    {
        Kinds = kinds;
        return Task.CompletedTask;
    }

    public int Opened { get; private set; }

    public RunningAppInfo? LastOpened { get; private set; }

    /// <summary>Holds <see cref="OpenAsync"/> back, for an app that takes a while to open.</summary>
    public Func<Task>? Opening { get; set; }

    /// <summary>Makes every session, in place of <see cref="Session"/>, for tests that run one after another.</summary>
    public Func<RunningAppInfo, ITestSession>? NewSession { get; set; }

    /// <summary>Opens the same app with another model, as after a change in Settings.</summary>
    public bool NewSessions { get; set; }

    public async Task<ITestSession> OpenAsync(RunningAppInfo app)
    {
        Opened++;
        LastOpened = app;
        if (Opening is { } opening)
        {
            await opening();
        }

        if (NewSession is { } open)
        {
            return open(app);
        }

        return app == Session.App && !NewSessions ? Session : Reopened = new FakeSession(app);
    }

    public Task<IDisposable?> WatchEscAsync(Action pressed)
    {
        Esc = pressed;
        return Task.FromResult<IDisposable?>(EscAllowed ? new Watch(() => Esc = null) : null);
    }

    /// <summary>The notifications shown, also those taken away since.</summary>
    public List<(string Title, string Text)> Notified { get; } = [];

    /// <summary>Called with each notification, to look at how things are then.</summary>
    public Action? Notifying { get; set; }

    /// <summary>How often <see cref="ClearNoticeAsync"/> was called.</summary>
    public int Cleared { get; private set; }

    /// <summary>Holds <see cref="ClearNoticeAsync"/> back, for a notification that is still on the screen.</summary>
    public Task Gone { get; set; } = Task.CompletedTask;

    /// <summary>How often <see cref="Chime"/> was called.</summary>
    public int Chimed { get; private set; }

    public void Notify(string title, string text)
    {
        Notified.Add((title, text));
        Notifying?.Invoke();
    }

    public Task ClearNoticeAsync(CancellationToken ct)
    {
        Cleared++;
        return Gone.WaitAsync(ct);
    }

    public void Chime() => Chimed++;

    /// <summary>Nothing can be written to the saved tests, as on a full disk, until the file "saved" is deleted.</summary>
    public void BlockSaving()
    {
        var saved = Path.Combine(_folder, "saved");
        Saved.Dispose();
        if (Directory.Exists(saved))
        {
            Directory.Delete(saved, recursive: true);
        }

        Directory.CreateDirectory(_folder);
        File.WriteAllText(saved, "");
    }

    public void Dispose()
    {
        // Windows doesn't delete a folder with an open file in it. A result reads the past tests in the background, and one that shows only just now is
        // still about to: this starts it, so that nothing starts later.
        var shown = _apps.Select(a => a.Page).OfType<ResultViewModel>().ToList();
        shown.ForEach(r => r.Compare());
        Task.WaitAll([.. _results.Concat(shown).Select(r => r.Reading)]);
        Saved.Dispose();
        if (!_isShared && Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private sealed class Watch(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}

/// <summary>A test whose steps and run the test method writes.</summary>
internal sealed class FakeSession(RunningAppInfo app) : ITestSession
{
    public RunningAppInfo App { get; } = app;

    public string? Waiting { get; set; }

    public bool IsWriting { get; set; }

    public List<string> Asked { get; } = [];

    public List<TestPlan> Plans { get; } = [];

    public bool AskedBeforeRisky { get; private set; }

    public Func<string, CancellationToken, Task<StepProposal>> Write { get; set; } = (_, _) => Task.FromResult(new StepProposal("", Steps("click Insert", "expect the rectangle")));

    public Func<TestPlan, ITestScreen, CancellationToken, Task<TestResult>> Run { get; set; } = (plan, _, _) => Task.FromResult(Passed(plan));

    public static IReadOnlyList<StepCommand> Steps(params string[] lines) => [.. lines.Select(l => StepParser.Parse(l)!)];

    public static TestResult Passed(TestPlan plan) => new(
        Verdict.Passed, false, [.. plan.Steps.Select((s, i) => new TestStep(s, Done(i + 1, s)))], null);

    public static StepResult Done(int number, StepCommand step, string? picture = null) => new(number, step, StepOutcome.Done, "done", picture, TimeSpan.FromSeconds(1));

    public Task<StepProposal> WriteStepsAsync(string what, CancellationToken ct)
    {
        Asked.Add(what);
        return Write(what, ct);
    }

    public Task<TestResult> RunAsync(TestPlan plan, ITestScreen screen, bool askBeforeRisky, CancellationToken ct)
    {
        Plans.Add(plan);
        AskedBeforeRisky = askBeforeRisky;
        return Run(plan, screen, ct);
    }
}
