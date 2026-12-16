using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>The window: which screen is open, and the question over it.</summary>
/// <param name="post">Runs something on the window's thread: the test runs on another one.</param>
public sealed class AppViewModel(IVera vera, ThemeViewModel theme, Action<Action> post) : ObservableObject
{
    private ObservableObject? _page;
    private QuestionViewModel? _question;

    public IVera Vera { get; } = vera;

    public ThemeViewModel Theme { get; } = theme;

    public ObservableObject? Page
    {
        get => _page;
        private set
        {
            if (Set(ref _page, value))
            {
                Raise(nameof(CanOpenSettings));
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

    /// <summary>Not while a test runs or is being written: the model must not change under it.</summary>
    public bool CanOpenSettings => Page is PickAppViewModel or ResultViewModel;

    public Command SettingsCommand => field ??= new Command(() => Page = new SettingsViewModel(this));

    /// <summary>Opens the setup when something is missing, else the apps.</summary>
    public async Task StartAsync()
    {
        var setup = new SetupViewModel(this);
        Page = setup;
        await setup.CheckAsync();
        if (setup.IsReady)
        {
            PickApp();
        }
    }

    public void PickApp(string? notice = null) => Page = new PickAppViewModel(this, notice);

    public async Task WriteTestAsync(RunningAppInfo app)
    {
        var write = new WriteTestViewModel(this, await Vera.OpenAsync(app));
        await write.LoadAsync();
        Page = write;
    }

    public void RunTest(ITestSession session, string name, TestPlan plan)
    {
        var run = new RunViewModel(this, session, name, plan);
        Page = run;
        _ = run.RunAsync();
    }

    internal void Show(ObservableObject page) => Page = page;

    internal void Post(Action action) => post(action);

    /// <summary>Asks over whatever screen is open. Can be called from any thread.</summary>
    /// <param name="ct">Takes the question away; the answer is then no.</param>
    public async Task<bool> AskAsync(string text, string yes = "Yes", string no = "No", CancellationToken ct = default)
    {
        var question = new QuestionViewModel(text, yes, no);
        post(() => Question = question);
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
                if (Question == question)
                {
                    Question = null;
                }
            });
        }
    }
}
