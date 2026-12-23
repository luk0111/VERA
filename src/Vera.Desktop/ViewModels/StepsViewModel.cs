using System.Collections.ObjectModel;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>One step the tester can change.</summary>
public sealed class StepRow : ObservableObject
{
    private readonly StepsViewModel _page;
    private string _text;
    private string? _error;
    private int _number;

    public StepRow(string text, StepsViewModel page)
    {
        (_text, _page) = (text, page);
        DeleteCommand = new Command(() => page.Delete(this));
    }

    public int Number
    {
        get => _number;
        set => Set(ref _number, value);
    }

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value ?? ""))
            {
                Error = null;
                _page.Look();
            }
        }
    }

    public string? Error
    {
        get => _error;
        private set => Set(ref _error, value);
    }

    public Command DeleteCommand { get; }

    public Command UpCommand => field ??= new Command(() => _page.Move(this, Number - 2), () => Number > 1);

    public Command DownCommand => field ??= new Command(() => _page.Move(this, Number), () => Number < _page.Steps.Count);

    public Command InsertAboveCommand => field ??= new Command(() => _page.Insert(Number - 1, ""));

    public Command InsertBelowCommand => field ??= new Command(() => _page.Insert(Number, ""));

    public Command CopyCommand => field ??= new Command(() => _page.Insert(Number, Text));

    /// <summary>The step, or null with <see cref="Error"/> saying what is wrong.</summary>
    public StepCommand? Read()
    {
        try
        {
            var step = StepParser.Parse(Text);
            Error = step is null ? "Write what to do, or delete this step" : ExpectGoneStep.Problem(step);
            return Error is null ? step : null;
        }
        catch (FormatException e)
        {
            Error = Words.StepProblem(e);
            return null;
        }
    }
}

/// <summary>"VERA will do this": the tester reads the steps, changes them if needed, and starts the test.</summary>
public sealed class StepsViewModel : SavablePage, ITestPage
{
    // Typing the address and pressing enter.
    private const int StepsToSite = 2;

    private readonly AppViewModel _app;
    private readonly TestPlan _plan;

    // The steps as this page opened with them, as Now gives them.
    private readonly List<(StepCommand? Step, string? Unread)> _opened;
    private readonly List<string> _leftOut = [];
    // With the place each had, the last one deleted on top.
    private readonly Stack<(StepRow Row, int At)> _deleted = new();
    private readonly ITestSession? _writtenIn;
    private ITestSession _session;
    private TaskSheet? _sheet;
    private UnderstoodViewModel? _understood;
    private string? _note;
    private string? _warning;
    private string? _error;
    private string _name;

    // The text's page the tester came back from; null before that.
    private WriteTestViewModel? _write;

    public StepsViewModel(AppViewModel app, ITestSession session, string name, TestPlan plan)
        : this(app, session, writtenIn: session, name, plan, plan.Steps.Select(s => s.ToString()!))
    {
    }

    /// <summary>The steps of a saved test as they are written there. The session that wrote them is gone.</summary>
    internal StepsViewModel(AppViewModel app, ITestSession session, SavedTest saved)
        : this(
            app, session, writtenIn: null, saved.Asked is [var first, ..] ? first : saved.What,
            new TestPlan([.. saved.Steps.Select(Parse).OfType<StepCommand>()], saved.LookAgain, saved.ProposedByVera, saved.Sheet) { Note = saved.Note }, saved.Steps)
    {
        _leftOut.AddRange(saved.LeftOut);
    }

    private StepsViewModel(AppViewModel app, ITestSession session, ITestSession? writtenIn, string name, TestPlan plan, IEnumerable<string> written)
        : base(app)
    {
        (_app, _session, _writtenIn, _plan, _name) = (app, session, writtenIn, plan, name);
        foreach (var step in written)
        {
            Steps.Add(new StepRow(step, this));
        }

        _opened = Now();
        Number();

        Understand(plan.Sheet);
    }

    /// <summary>A step is new, has moved or is back, so the tester's cursor goes to it.</summary>
    public event EventHandler<StepRow>? Focus;

    public RunningAppInfo App => _session.App;

    /// <summary>What the tester asked VERA to check. It can change on the text's page while the steps stay.</summary>
    public string Name
    {
        get => _name;
        private set => Set(ref _name, value);
    }

    public string AppName => Words.AppName(_session.App.Name);

    /// <summary>What the model understood from the task; null when it didn't say.</summary>
    public UnderstoodViewModel? Understood
    {
        get => _understood;
        private set => Set(ref _understood, value);
    }

    public ObservableCollection<StepRow> Steps { get; } = [];

    /// <summary>Why the first two steps open a site; null when they don't, or when the tester changed them.</summary>
    public string? Note
    {
        get => _note;
        private set => Set(ref _note, value);
    }

    /// <summary>VERA can't know yet what comes after these steps.</summary>
    public bool LooksAgain => _plan.LookAgain;

    /// <summary>Only the session that wrote steps after which VERA looks again knows how the test goes on.</summary>
    internal bool CanGoOn => !LooksAgain || _session == _writtenIn;

    /// <summary>Steps that may change something, a test that checks nothing, or conditions no step checks.</summary>
    public string? Warning
    {
        get => _warning;
        private set => Set(ref _warning, value);
    }

    public string? Error
    {
        get => _error;
        internal set => Set(ref _error, value);
    }

    /// <summary>Which step Undo brings back; null when there is none.</summary>
    public string? DeletedText => _deleted.TryPeek(out var last) ? $"Step {last.At + 1} deleted." : null;

    public Command AddCommand => field ??= new Command(() => Insert(Steps.Count, ""));

    public Command UndoCommand => field ??= new Command(Undo);

    public Command RunCommand => field ??= new Command(RunAsync);

    public Command BackCommand => field ??= new Command(BackAsync);

    // An answer to VERA that is half written is only on the text's page, so it is part of the test here too.
    public override SavedTest Snapshot() => _write?.Snapshot() ?? SnapshotFor(Name, []);

    /// <summary>These steps with what is on the text's page.</summary>
    internal SavedTest SnapshotFor(string what, IReadOnlyList<string> asked) => new("", App.Name, default, what)
    {
        Asked = asked,
        Steps = [.. Steps.Select(s => s.Text)],
        LookAgain = LooksAgain,
        ProposedByVera = _plan.ProposedByVera && IsAsOpened,
        Sheet = _sheet,
        Note = Note,
        LeftOut = [.. _leftOut],
        Talk = _app.Talk.Lines,
    };

    /// <param name="to">The place it gets, counted from 0; past an end means that end.</param>
    internal void Move(StepRow row, int to)
    {
        var from = Steps.IndexOf(row);
        Drag(row, to);
        Drop(row, from);
    }

    /// <summary>Moves the row while the tester drags it; what follows from the new order waits for <see cref="Drop"/>.</summary>
    internal void Drag(StepRow row, int to)
    {
        var from = Steps.IndexOf(row);
        if (from < 0)
        {
            return;
        }

        to = Math.Clamp(to, 0, Steps.Count - 1);
        if (from != to)
        {
            Steps.Move(from, to);
            Number();
        }
    }

    /// <param name="from">Where the row was before it was moved.</param>
    internal void Drop(StepRow row, int from)
    {
        var at = Steps.IndexOf(row);
        if (at >= 0 && at != from)
        {
            Changed();
            Focus?.Invoke(this, row);
        }
    }

    internal void Insert(int at, string text)
    {
        var row = new StepRow(text, this);
        Steps.Insert(at, row);
        Changed();
        Focus?.Invoke(this, row);
    }

    internal void Delete(StepRow row)
    {
        _deleted.Push((row, Steps.IndexOf(row)));
        Steps.Remove(row);
        Changed();
        Raise(nameof(DeletedText));
    }

    // The row itself comes back, so what was changed in others since stays.
    private void Undo()
    {
        if (_deleted.TryPop(out var last))
        {
            Steps.Insert(Math.Min(last.At, Steps.Count), last.Row);
            Changed();
            Raise(nameof(DeletedText));
            // The Undo button goes away with the last one, and the keyboard with it.
            if (_deleted.Count == 0)
            {
                Focus?.Invoke(this, last.Row);
            }
        }
    }

    private void Changed()
    {
        Number();
        Error = null;
        Look();
    }

    private void Number()
    {
        for (var i = 0; i < Steps.Count; i++)
        {
            Steps[i].Number = i + 1;
        }

        // Also when a row keeps its number: it may have become the last, or stopped being it.
        foreach (var row in Steps)
        {
            row.UpCommand.Refresh();
            row.DownCommand.Refresh();
        }
    }

    private async Task RunAsync()
    {
        if (Steps.Count == 0)
        {
            Error = "Add a step first";
            return;
        }

        var steps = Steps.Select(s => s.Read()).ToList();
        if (steps.Contains(null))
        {
            Error = null;
            return;
        }

        var session = await _app.StillOpenAsync(_session);
        if (session != _session)
        {
            _session = session;
            if (LooksAgain)
            {
                // Only the session that wrote these steps knows how the test goes on.
                _app.Show(await WriteAsync($"{AppName} was closed and opened again, so VERA has to write the steps again."));
                return;
            }
        }

        // The rules for steps the AI wrote end where the tester changed them: from then on they are the tester's own.
        var same = IsAsOpened;
        var now = steps.OfType<StepCommand>().ToList();
        // Said, so the saved test tells which conditions it was run without.
        var without = _leftOut.Count == 0 ? "" : $" Left out: {string.Join("; ", _leftOut.Select(c => c.TrimEnd('.')))}.";
        _app.Talk.Tester(same ? $"Run the test.{without}" : $"I changed the steps.{without} Run these:\n{Conversation.Numbered(now)}");
        _app.RunTest(_session, Name, new TestPlan(now, _plan.LookAgain, _plan.ProposedByVera && same, _sheet) { Note = Note });
    }

    async Task<ObservableObject> ITestPage.WithNewSettingsAsync()
    {
        _session = await _app.Vera.OpenAsync(_session.App);

        // Only the model that wrote these steps knows how the test goes on.
        return LooksAgain ? await WriteAsync() : this;
    }

    /// <summary>The steps stay, but run in another session from now on.</summary>
    internal void GoOnIn(ITestSession session) => _session = session;

    /// <summary>The tester comes back to the steps from the text's page. Back leads there again.</summary>
    /// <param name="name">What the steps are for now.</param>
    internal void ComeFrom(WriteTestViewModel write, string name)
    {
        (_write, Name) = (write, name);
        ClearSaved();
    }

    private async Task BackAsync() => _app.Show(await WriteAsync());

    private async Task<WriteTestViewModel> WriteAsync(string? answer = null)
    {
        if (_write is not null)
        {
            return await _write.InAsync(_session, answer);
        }

        var write = new WriteTestViewModel(_app, _session, Name, answer, stepsBefore: this);
        await write.LoadAsync();
        return write;
    }

    private void Understand(TaskSheet? sheet)
    {
        _sheet = sheet;
        Understood = sheet is null ? null : new UnderstoodViewModel(sheet, leaveOut: condition => LeaveOut(sheet, condition));
        Look();
    }

    private void LeaveOut(TaskSheet sheet, string condition)
    {
        _leftOut.Add(condition);
        Understand(sheet.Without(condition));
    }

    internal void Look()
    {
        ClearSaved();
        var steps = Steps.Select(s => Parse(s.Text)).ToList();
        Note = Now().Take(StepsToSite).SequenceEqual(_opened.Take(StepsToSite)) ? _plan.Note : null;
        Understood?.IsNotOpenYet = Note is not null;

        var risky = steps.Select((s, i) => (s, before: steps.ElementAtOrDefault(i - 1), number: i + 1))
            .Where(s => s.s is not null && StepProposal.DeservesALook(s.s, _app.Vera.Rules) && !StepProposal.OnlyOpensASite(s.s, s.before, App.Name))
            .Select(s => s.number).ToList();
        var checks = LooksAgain || new StepProposal("", [.. steps.OfType<StepCommand>()]).ChecksSomething;
        var about = risky.Count > 0 ? $"Look at step {string.Join(", ", risky)}: it may send, change or delete something."
            : checks ? null
            : "No step checks a result, so \"Passed\" would only mean VERA could do the steps. Add one, e.g. expect the results list.";
        var open = Unchecked(steps);
        var missing = open.Count == 0 ? null
            : $"Nothing checks: {string.Join("; ", open.Select(c => c.TrimEnd('.')))}. The test can't pass until a step checks it, or you leave it out.";
        Warning = about is null || missing is null ? about ?? missing : $"{about}\n{missing}";
    }

    // Nobody changed the steps. Written another way they are still the same.
    private bool IsAsOpened => Now().SequenceEqual(_opened);

    // Every row: one this version of VERA can't read only has its text.
    private List<(StepCommand? Step, string? Unread)> Now() => [.. Steps.Select(s => Parse(s.Text) is { } step ? (step, (string?)null) : ((StepCommand?)null, s.Text))];

    // Also marks them, so each can be left out. When VERA looks again, the steps written then may still check them.
    private IReadOnlyList<string> Unchecked(IReadOnlyList<StepCommand?> steps)
    {
        if (_sheet is null || LooksAgain)
        {
            return [];
        }

        var open = _sheet.Unchecked([.. steps.OfType<StepCommand>().Select(s => s.ToString()!)]);
        foreach (var condition in Understood?.Conditions ?? [])
        {
            condition.CanLeaveOut = open.Contains(condition.Text);
        }

        return open;
    }

    private static StepCommand? Parse(string text)
    {
        try
        {
            return StepParser.Parse(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
