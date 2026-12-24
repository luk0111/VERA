using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>What the menu on the left leads to.</summary>
public enum Section
{
    Home,
    Test,
    Past,
    Settings,
}

/// <summary>A page of a test that isn't running, which the tester can leave and come back to.</summary>
internal interface ITestPage
{
    /// <summary>The model or the way of looking changed in Settings meanwhile.</summary>
    /// <returns>The page to go on with.</returns>
    Task<ObservableObject> WithNewSettingsAsync();
}

/// <summary>The window: which screen is open, and the question over it.</summary>
/// <param name="post">Runs something on the window's thread: the test runs on another one.</param>
public sealed class AppViewModel(IVera vera, ThemeViewModel theme, Action<Action> post) : ObservableObject
{
    private ObservableObject? _page;
    private ObservableObject? _test;
    private (string?, bool) _testSettings;
    private readonly List<QuestionViewModel> _questions = [];
    private QuestionViewModel? _question;

    public IVera Vera { get; } = vera;

    public ThemeViewModel Theme { get; } = theme;

    /// <summary>Of the test that is being made, runs or just ran.</summary>
    internal Conversation Talk { get; private set; } = new();

    public ObservableObject? Page
    {
        get => _page;
        private set
        {
            if (Set(ref _page, value))
            {
                if (value is PickAppViewModel or WriteTestViewModel or StepsViewModel or ResultViewModel { IsPast: false })
                {
                    (_test, _testSettings) = (value, ModelSettings);
                }

                Raise(nameof(HasMenu));
                Raise(nameof(HasTopBar));
                Raise(nameof(IsTest));
                Raise(nameof(IsPast));
                Raise(nameof(IsSettings));
                RefreshMenu();
            }
        }
    }

    public QuestionViewModel? Question
    {
        get => _question;
        private set
        {
            if (Set(ref _question, value))
            {
                Raise(nameof(HasQuestion));
            }
        }
    }

    public bool HasQuestion => Question is not null;

    /// <summary>Not on the front page or before VERA is set up, and not while a test runs: VERA's window is small then, and the model must not change under it.</summary>
    public bool HasMenu => Page is not (null or HomeViewModel or SetupViewModel or RunViewModel);

    /// <summary>VERA's name on top of the pages without the menu. The front page has it in big.</summary>
    public bool HasTopBar => !HasMenu && Page is not HomeViewModel;

    public bool IsTest => Section == Section.Test;

    public bool IsPast => Section == Section.Past;

    public bool IsSettings => Section == Section.Settings;

    /// <summary>The test where the tester left it. From its result, or from the list of apps, a new one.</summary>
    public Command TestCommand => field ??= new Command(OpenTestAsync, () => CanUseMenu);

    /// <summary>VERA's name in the menu leads back to the front page.</summary>
    public Command HomeCommand => field ??= new Command(() => Leave(() => new HomeViewModel(this)), () => CanUseMenu);

    public Command PastCommand => field ??= new Command(() => Leave(() => new PastTestsViewModel(this)), () => CanUseMenu);

    public Command SettingsCommand => field ??= new Command(
        () =>
        {
            if (!IsSettings)
            {
                Page = new SettingsViewModel(this);
            }
        },
        () => CanUseMenu);

    private Section Section => Page switch
    {
        HomeViewModel or SetupViewModel => Section.Home,
        SettingsViewModel => Section.Settings,
        PastTestsViewModel or ResultViewModel { IsPast: true } => Section.Past,
        _ => Section.Test,
    };

    // While VERA writes the steps the page waits for them.
    private bool CanUseMenu => Page is HomeViewModel || (HasMenu && Page is not WriteTestViewModel { IsWorking: true });

    // What a test was opened with.
    private (string?, bool) ModelSettings => (Vera.Settings.SelectedProfile, Vera.Settings.PictureOnly);

    /// <summary>Opens the setup when something is missing, else the front page.</summary>
    public async Task StartAsync()
    {
        var setup = new SetupViewModel(this);
        Page = setup;
        await setup.CheckAsync();
        // The tester may have gone on already while a slow first check still ran.
        if (setup.IsReady && Page == setup)
        {
            Page = new HomeViewModel(this);
        }
    }

    /// <summary>Goes on with a test that is being written, else starts with the apps.</summary>
    internal Task StartTestingAsync()
    {
        if (_test is WriteTestViewModel or StepsViewModel)
        {
            return OpenTestAsync();
        }

        PickApp();
        return Task.CompletedTask;
    }

    public void PickApp(string? notice = null) => Page = new PickAppViewModel(this, notice);

    public async Task WriteTestAsync(RunningAppInfo app)
    {
        var write = new WriteTestViewModel(this, await Vera.OpenAsync(app));
        await write.LoadAsync();
        Talk = new Conversation();
        Page = write;
    }

    /// <summary>The test as it is, or a new one when its app was closed and opened again since: that is another process.</summary>
    internal async Task<ITestSession> StillOpenAsync(ITestSession session)
    {
        var apps = Vera.Apps();
        return apps.All(a => a.ProcessId != session.App.ProcessId) && apps.FirstOrDefault(a => a.Name == session.App.Name) is { } again
            ? await Vera.OpenAsync(again)
            : session;
    }

    public void RunTest(ITestSession session, string name, TestPlan plan)
    {
        var run = new RunViewModel(this, session, name, plan);
        Page = run;
        Unwatched.Start(run.RunAsync());
    }

    internal void Show(ObservableObject page) => Page = page;

    /// <summary>Goes on with a past test, and with what was said then.</summary>
    internal void GoOn(PastTest test, StepsViewModel steps)
    {
        Talk = new Conversation(test.Talk);
        Page = steps;
    }

    internal void RefreshMenu()
    {
        HomeCommand.Refresh();
        TestCommand.Refresh();
        PastCommand.Refresh();
        SettingsCommand.Refresh();
    }

    private async Task OpenTestAsync()
    {
        if (IsTest)
        {
            // What is being written is never thrown away by a click on the menu; Back does that.
            if (Page is not (WriteTestViewModel or StepsViewModel))
            {
                PickApp();
            }

            return;
        }

        if (_test is null or PickAppViewModel)
        {
            Leave(() => new PickAppViewModel(this));
            return;
        }

        var page = _test;
        if (_testSettings != ModelSettings && page is ITestPage test)
        {
            page = await test.WithNewSettingsAsync();
        }

        Leave(() => page);
    }

    private void Leave(Func<ObservableObject> open)
    {
        // A model that doesn't answer can't test anything.
        Page = Page is SettingsViewModel { Setup: { IsReady: false, Model.IsChecking: false } setup } ? setup : open();
    }

    internal void Post(Action action) => post(action);

    /// <summary>Asks over whatever screen is open. Can be called from any thread.</summary>
    /// <param name="ct">Takes the question away; the answer is then no.</param>
    public Task<bool> AskAsync(string text, string yes = "Yes", string no = "No", CancellationToken ct = default) =>
        AskAsync(new QuestionViewModel(text, yes, no), ct);

    /// <summary>Says that something nobody expected went wrong. Can be called from any thread.</summary>
    internal Task TellAsync(Exception error) =>
        AskAsync(new QuestionViewModel($"Something went wrong: {ModelErrors.Describe(error, Vera.Model)}", yes: null, "OK"), CancellationToken.None);

    private async Task<bool> AskAsync(QuestionViewModel question, CancellationToken ct)
    {
        // One at a time: whoever asked the open one is still waiting for its answer.
        post(() =>
        {
            _questions.Add(question);
            Question ??= question;
        });
        try
        {
            await using (ct.Register(() => question.Close(false)))
            {
                return await question.Answer;
            }
        }
        finally
        {
            post(() =>
            {
                _questions.Remove(question);
                if (Question == question)
                {
                    // Closed first, so the next one starts with its safe answer picked.
                    Question = null;
                    Question = _questions.FirstOrDefault();
                }
            });
        }
    }
}
