using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

using Vera.Core;
using Vera.Input;
using Vera.Knowledge;
using Vera.Llm;
using Vera.Replay;
using Vera.Reporting;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Runs a chain of steps the tester wrote in a running app. The command decides the action; the model only finds each element, as Find does
/// (<see cref="ElementFinder"/>), and code checks text for <c>expect … contains</c>. No agent decides what to do.
/// Before each step it reads the window. It saves one screenshot per step and stops at the first step that isn't done.
/// A slow app gets time: a step whose element isn't there yet (or is disabled, or an expect that doesn't hold yet) reads the window again,
/// ten times over <paramref name="wait"/>, before it gives up. The model is asked again only when the window's elements changed.
/// </summary>
/// <param name="pause">How long the app gets to react after each click, type or key press.</param>
/// <param name="wait">How long a step waits for the app; <see cref="DefaultWait"/> when null. Zero reads once.</param>
/// <param name="front">Brings the window that was in front when the run started, VERA's own, back to ask about a risky step and when the run ends (#58). Null leaves the app in front.</param>
/// <param name="apiKeyNames">The secrets that hold VERA's own model API keys. A <c>type</c> step that names one is not done: they never go into the app.</param>
/// <param name="trail">Where the secrets typed so far are kept out of every reading, shared with Find and the chat; this runner's own when null.</param>
/// <param name="mode">How the app is read: its list of elements, or the picture of the screen.</param>
/// <param name="rules">What asks first, and what VERA never does in steps it proposed; <see cref="RiskRules.Default"/> when null.</param>
/// <param name="textReader">Reads the text in each screenshot, so checks can find plain text (#60); null reads only the elements.</param>
/// <param name="hideWords">For a model that doesn't run on this computer: the saved screenshots are covered like the model's (#31). Null covers nothing.</param>
/// <param name="privacy">What the tester ticked to cover for this app (#31).</param>
/// <param name="pictures">Finds faces, documents and codes to cover on the picture, on this computer.</param>
/// <param name="busy">Told by the model's client while it waits for a busy model.</param>
/// <param name="knowledge">What VERA knows about kinds of apps and objects, to find the main place to write without the model and to check what the model picks (<see cref="ElementCheck"/>);
/// null always asks the model and takes its first answer.</param>
/// <param name="secondLook">How long the model gets to think again about an answer that can be used already; <see cref="DefaultSecondLook"/> when null.</param>
public sealed partial class StepRunner(
    Func<AppTarget, IAppAdapter> newAdapter, ILlmClient llm, ISecretStore secrets, string outputDirectory, TimeSpan pause, TimeSpan? wait = null,
    IFrontWindow? front = null, IReadOnlyCollection<string>? apiKeyNames = null, SecretTrail? trail = null, RiskRules? rules = null,
    ITextReader? textReader = null, string? memoryDirectory = null, IReadOnlyCollection<string>? hideWords = null, InteractionMode mode = InteractionMode.UiTree,
    PrivacyChoice? privacy = null, IPictureFinder? pictures = null, ModelBusy? busy = null, UiKnowledge? knowledge = null, TimeSpan? secondLook = null)
{
    /// <summary>Says when the model is busy and VERA waits to ask it again.</summary>
    public ModelBusy? Busy => busy;

    /// <summary>The pause after each action in the app.</summary>
    public static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(1);

    /// <summary>How long a step waits for the app before it gives up.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(5);

    /// <summary>How long a step waits in Pure Computer Vision mode: each reading asks the model, so it is slow.</summary>
    public static readonly TimeSpan VisionWait = TimeSpan.FromSeconds(30);

    /// <summary>How long a second look may take when there is an answer already: a busy model can keep a test waiting for a minute.</summary>
    public static readonly TimeSpan DefaultSecondLook = TimeSpan.FromSeconds(10);

    /// <summary>How often <see cref="ScrollUntilStep"/> scrolls before it gives up. Each time can cost one question to the model.</summary>
    internal const int MaxScrolls = 10;

    // Before VERA knows how far one notch moves this app: little enough not to jump past anything.
    internal const int FirstNotches = 3;

    private readonly TimeSpan _wait = wait ?? DefaultWait;
    private readonly TimeSpan _secondLook = secondLook ?? DefaultSecondLook;

    /// <summary>The window in front now, e.g. VERA's before the first of several batches; null when it can't be known.</summary>
    public FrontWindow? FrontNow() => front?.Current();

    /// <summary>Brings <paramref name="window"/> to the front, e.g. VERA's after the last batch; does nothing for null.</summary>
    public Task BringBackAsync(FrontWindow? window) => FocusReturn.BringBackAsync(front, window);

    /// <param name="approveRisky">Asked before a click or drop on an element with a risky name, or a risky key (<see cref="RiskRules"/>); gets what VERA is about to do, e.g. <c>click button "Delete"</c>, with more sentences when it could be another place; no full stop at the end. False stops the run. Null acts without asking.</param>
    /// <param name="progress">Told about each step as soon as it's finished.</param>
    /// <param name="activity">Told what VERA is doing in the running step, each time that changes.</param>
    /// <param name="window">The picked window (<see cref="RunningAppInfo.Window"/>); 0 finds it by <paramref name="windowTitle"/>.</param>
    /// <param name="ct">The tester's stop: cancelling it ends the run at once with <see cref="StepRunResult.StoppedByTester"/>, not an exception.</param>
    /// <param name="proposedByVera">The AI proposed the steps and the tester didn't change them: a click or drop on an element named in <see cref="RiskRules.NeverDo"/> isn't done, even when approved (#38).</param>
    /// <param name="askIn">VERA's window, to ask about risky steps in and to come back to at the end; null takes the window in front when the run starts.
    /// A batch after the first starts with the app in front, so the chat notes VERA's window once with <see cref="FrontNow"/> (#105).</param>
    /// <param name="leaveAppInFrontIfDone">More steps follow once the model has seen the app again (#105): when every step was done, the app stays in front,
    /// so a menu the steps opened stays open. A run that didn't go through still brings <paramref name="askIn"/> back.</param>
    /// <param name="goal">What the test is for, in the tester's words or the task sheet's. The model reads it when it is asked for an element to click or type into,
    /// with the secrets typed so far hidden; null tells it nothing.</param>
    /// <param name="parts">Tell the parts of each step (<see cref="StepPart"/>) with its activity and its result. After each action the window is read again
    /// to see whether it had an effect; the next step starts from that reading. Enter right after an address was typed into a browser's address bar
    /// isn't done when the browser stayed where it was, or shows an error page.</param>
    /// <param name="stepsBefore">How many steps of the same test ran before these, so a message names a step by the number the tester sees.</param>
    /// <param name="changedNothing"><see cref="StepRunResult.ChangedNothing"/> of the steps before these; null when there are none.</param>
    /// <param name="site">The site the test is about: with <paramref name="parts"/>, a step on another one says so. It never stops the test. Null says nothing.</param>
    /// <exception cref="InvalidOperationException">The app is closed or has no window.</exception>
    /// <remarks>
    /// An error that isn't about one step, e.g. the model can't be reached, ends the run: the result keeps the steps finished so far,
    /// the verdict is <see cref="Verdict.Inconclusive"/>, and <see cref="StepRunResult.StoppedBy"/> holds the error.
    /// A stop by the tester works the same way, without an error.
    /// </remarks>
    public async Task<StepRunResult> RunAsync(
        int processId,
        string windowTitle,
        IReadOnlyList<StepCommand> steps,
        Func<string, Task<bool>>? approveRisky,
        IProgress<StepResult>? progress,
        IProgress<StepActivity>? activity,
        CancellationToken ct,
        nint window = 0,
        bool proposedByVera = false,
        string? appName = null,
        ReplaySource? replay = null,
        FrontWindow? askIn = null,
        bool leaveAppInFrontIfDone = false,
        string? goal = null,
        bool parts = false,
        int stepsBefore = 0,
        int? changedNothing = null,
        TestSite? site = null)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var started = DateTimeOffset.Now;

        // A replay goes by its record alone, and nothing it does is learned (#37).
        var memory = replay is null && memoryDirectory is not null && appName is not null ? new Memories(memoryDirectory, appName, knowledge ?? UiKnowledge.Default) : null;
        var target = new AppTarget(windowTitle, AppPlatform.Desktop, "", ProcessId: processId, Window: window, Mode: mode);
        var results = new List<StepResult>();
        Exception? stoppedBy = null;
        var stoppedByTester = false;

        // Its own folder, even for a second run in the same second, so no run overwrites another's screenshots (#128).
        string folder;
        try
        {
            folder = OutputNames.NewRunFolder(outputDirectory, DateTime.Now);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Every step would fail to save its screenshot: the run ends before its first step.
            folder = Path.GetFullPath(outputDirectory);
            stoppedBy = e;
        }

        // Unless told otherwise, the tester just started the run, so VERA's window is in front.
        var asksIn = askIn ?? front?.Current();
        Run? opener = null;
        ScreenState? lastReading = null;
        TypedAddress? typed = null;

        var adapter = newAdapter(target);
        await using (adapter.ConfigureAwait(false))
        {
            try
            {
                await adapter.StartAsync(target, ct).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Whatever the stop interrupted, the tester asked for it; nothing ran yet.
            catch (Exception) when (ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                stoppedByTester = true;
            }

            for (var i = 0; i < steps.Count && !stoppedByTester && stoppedBy is null; i++)
            {
                StepResult result;
                string? elsewhere;
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var recorded = replay is null ? null : replay.Record.Steps.FirstOrDefault(s => s.Number == i + 1)?.Found ?? [];
                    var run = new Run(this, adapter, target, i + 1, steps[i], i + 1 < steps.Count ? steps[i + 1] : null, folder, approveRisky, proposedByVera, asksIn, opener, activity, recorded, memory, appName, goal, parts, site, ct);
                    result = await run.ExecuteAsync(lastReading, typed).ConfigureAwait(false);
                    (lastReading, typed, elsewhere) = (run.After, run.Typed, run.Elsewhere);

                    // A step may turn what the stop interrupted into its own failure; it's still the tester's stop.
                    ct.ThrowIfCancellationRequested();

                    // What may have opened a menu: the last click, right click or hover. Looking changes nothing; anything else does.
                    opener = steps[i] switch
                    {
                        ClickStep or RightClickStep or HoverStep => run,
                        ExpectShownStep or ExpectGoneStep or ExpectContainsStep or ExpectTitleStep => opener,
                        _ => null,
                    };
                }
#pragma warning disable CA1031 // The tester stopped the run: the step that was running is dropped, the steps done so far are kept.
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    stoppedByTester = true;
                    break;
                }

                // Any error outside one step's own failures ends the run; the caller gets the steps done so far and the error.
                catch (Exception e)
#pragma warning restore CA1031
                {
                    stoppedBy = e;
                    break;
                }

                if (result.Outcome != StepOutcome.Done)
                {
                    string?[] hints = [changedNothing is { } earlier ? $"Step {earlier} didn't seem to change anything." : null, elsewhere];
                    foreach (var hint in hints.OfType<string>())
                    {
                        // The model's own words may end without a full stop.
                        var said = result.Message.TrimEnd();
                        var stop = said is "" or [.., '.' or '!' or '?' or '…'] ? "" : ".";
                        result = result with { Message = $"{said}{stop} {hint}" };
                    }
                }
                else if (result.Parts?.Any(p => p is { Kind: StepPartKind.Check, State: PartState.NotSure, Text: StepEffect.NothingChanged }) == true)
                {
                    changedNothing = stepsBefore + result.Number;
                }

                results.Add(result);
                progress?.Report(result);
                if (result.Outcome != StepOutcome.Done)
                {
                    break;
                }
            }
        }

        // Back to VERA's window, so the tester can read the result and type again without clicking it (#58).
        var wentThrough = stoppedBy is null && !stoppedByTester && results.Count == steps.Count && results.All(r => r.Outcome == StepOutcome.Done);
        if (!(leaveAppInFrontIfDone && wentThrough))
        {
            await FocusReturn.BringBackAsync(front, asksIn).ConfigureAwait(false);
        }

        var verdict = stoppedBy is not null || stoppedByTester ? Verdict.Inconclusive : results.LastOrDefault()?.Outcome switch
        {
            StepOutcome.CheckFailed => Verdict.Failed,
            StepOutcome.NotDone => Verdict.Inconclusive,
            _ => Verdict.Passed,
        };
        var runResult = new StepRunResult(verdict, results, folder, stoppedBy, stoppedByTester) { ChangedNothing = changedNothing };
        Record(runResult, steps, appName ?? windowTitle, windowTitle, started, replay?.Name, proposedByVera);
        if (memory is not null)
        {
            Learn(memory, results, passed: verdict == Verdict.Passed);
        }

        return runResult;
    }

    // Named by the second; a run that starts in the same second as another (a replay right after it) gets "-2", "-3"…, so neither is overwritten.
    // Only runs that passed teach: a wrong pick that made a run fail isn't kept. Text VERA read can't be acted on, so it isn't remembered.
    // Nor is a place where nothing visibly happened: it may be the wrong one, and the next run would go straight to it. One that was remembered before is
    // forgotten then, whether the run passed or not. A check that doesn't hold says something about the app, not about the place.
    private static void Learn(Memories memories, IReadOnlyList<StepResult> results, bool passed)
    {
        var learned = new HashSet<AppMemory>();
        foreach (var (result, found) in results.SelectMany(r => (r.Found ?? []).Select(f => (r, f))))
        {
            var worked = result.Outcome == StepOutcome.Done && result.Parts?.Any(p => p is { Kind: StepPartKind.Check, State: not PartState.Done }) != true;
            if (found.Element is not { } element || TextLines.Is(element) || memories.For(found.WindowTitle) is not { } memory)
            {
                continue;
            }

            if (worked && passed)
            {
                memory.Remember(found.Description, Recorded(element, found.Window));
                learned.Add(memory);
            }
            else if (!worked && found.FromMemory && !StepProposal.IsCheck(result.Step) && memory.Forget(found.Description))
            {
                learned.Add(memory);
            }
        }

        try
        {
            foreach (var memory in learned)
            {
                memory.Save();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing learned this time; the AI is asked again next time, as before.
        }
    }

    // run.json next to the screenshots, so the run can be replayed without the AI (#36). A run that can't be saved still reports its result.
    private static void Record(StepRunResult result, IReadOnlyList<StepCommand> steps, string app, string windowTitle, DateTimeOffset started, string? replayOf, bool proposedByVera)
    {
        var done = result.Steps.ToDictionary(s => s.Number);
        var record = new RunRecord(
            app,
            windowTitle,
            started,
            result.Verdict.ToString(),
            [.. steps.Select((step, i) => done.TryGetValue(i + 1, out var r)
                ? new StepRecord(r.Number, step.ToString(), r.Outcome.ToString(), r.Message, [.. (r.Found ?? []).Select(Recorded)], r.ScreenshotPath is { } path ? Path.GetFileName(path) : null)
                : new StepRecord(i + 1, step.ToString(), null, null, [], null))],
            replayOf,
            proposedByVera);
        try
        {
            RunRecordFile.Save(result.Folder, record);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing to replay later; the run itself went as reported.
        }
    }

    private static FoundRecord Recorded(ElementLookup found) => new(found.Description, found.Element is { } e ? Recorded(e, found.Window) : null, found.Reason);

    // A box the model drew keeps its window's place and size, so a replay or memory can put it back without the model. Other elements are saved as before.
    private static ElementRecord Recorded(UiElement e, ScreenRect? window)
    {
        var box = IsDrawnBox(e) ? window : null;
        return new(
            e.Role, e.Name, e.Locator, e.Occurrence, e.Bounds.X, e.Bounds.Y, e.Bounds.Width, e.Bounds.Height,
            e.Source == ElementSource.Vision ? nameof(ElementSource.Vision) : null, box?.Width, box?.Height, box?.X, box?.Y);
    }

    /// <summary>A box found in the window's picture that isn't a line of text VERA read: text is found again by what it says, a box only by its place.</summary>
    internal static bool IsDrawnBox(UiElement e) => e.Source == ElementSource.Vision && e.Role != VisionRoles.ReadText && !TextLines.Is(e);

    // `since`: how long ago VERA acted.
    private Task PauseAsync(CancellationToken ct, TimeSpan since = default) => pause > since ? Task.Delay(pause - since, ct) : Task.CompletedTask;

    // Read with OCR, a picture that keeps changing (an animation) is waited for this long, or this many readings, before a check goes on.
    private static readonly TimeSpan SettleCap = TimeSpan.FromSeconds(3);
    private const int SettleReads = 3;

    // Ten readings over the wait: every 0.5 s for 5 s.
    private TimeSpan ReadEvery => _wait / 10;

    // After an action that doesn't seem to have an effect, a slow page gets this many more readings, this far apart at most.
    private const int MoreLooks = 2;
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(0.5);

    // Once a site is there, a page that is still loading gets this many more looks.
    private const int LooksToSettle = 3;

    // Every common browser goes to its address bar, or opens a new tab with the focus in its address bar, with these; on a Mac the input layer presses Cmd for Ctrl.
    // A page can take the first for itself, but not the second.
    private const string AddressBarKeys = "ctrl+l";
    private const string NewTabKeys = "ctrl+t";

    // How much of the address bar looks different once it has the focus, at least: its text is selected then.
    private const double Focused = 0.1;

    private const string AddressBarName = "field \"address bar\"";

    private static string AddressBarKeysShown => OperatingSystem.IsMacOS() ? "Cmd+L" : "Ctrl+L";

    private TimeSpan LooksApart => ReadEvery < LookEvery ? ReadEvery : LookEvery;

    /// <summary>An address that was typed in a browser.</summary>
    /// <param name="Text">What was typed, without any secret.</param>
    /// <param name="Before">The last reading before it was typed: afterwards the bar shows the new address over the old page.</param>
    /// <param name="ByKeys">It went into the address bar, which VERA reaches with keys, and not into a field that was found.</param>
    /// <param name="OnPage">It went into a field on the page, where it is only searched for.</param>
    private sealed record TypedAddress(TestSite Site, string Text, ScreenState Before, bool ByKeys, bool OnPage);

    // One step: read, find with the model, act or check, save the screenshot.
    private sealed partial class Run(
        StepRunner runner, IAppAdapter adapter, AppTarget target, int number, StepCommand step, StepCommand? next, string folder,
        Func<string, Task<bool>>? approveRisky, bool proposedByVera, FrontWindow? asksIn, Run? opener, IProgress<StepActivity>? activity,
        IReadOnlyList<FoundRecord>? recorded, Memories? memory, string? appName, string? goal, bool parts, TestSite? site, CancellationToken ct)
    {
        private StepCommand Step => step;

        // What the first run found in this step, in a replay; null otherwise.
        private IReadOnlyList<FoundRecord>? FirstRun => recorded;

        private readonly Stopwatch _clock = new();
        private readonly List<ElementLookup> _found = [];
        private ScreenState? _screen;
        private UiElement? _element;

        // The latest reading as it came, without the text, boxes and kinds the step adds to _screen; and the one the step first acted on.
        private ScreenState? _asRead;
        private ScreenState? _before;

        // What _element was looked for as, so a later step (after a menu closed) can ask the model for it again.
        private string? _lookedFor;

        // The model's first pick, when it was refused and the second is on the same place: what the step acts on may still be what the first name says.
        private UiElement? _firstCalled;

        // What the model picked and VERA refused in this step. The boxes stay in the adapter's readings of the same picture, and the model can go back to them.
        private readonly List<UiElement> _refused = [];

        // The places the model compared in its latest answer; null when it wasn't asked, or VERA found the element without it.
        private ComparedPlaces? _compared;

        // The model was asked again because its first answer was in doubt. That happens once in a step.
        private bool _lookedTwice;

        // Every element the step had in hand, with the step's words for it: a part's text may have to use those instead of its name.
        private readonly List<(UiElement Element, string Description)> _calledAs = [];

        // For a box the model drew on an earlier reading of the same page: what the lines say now, where they were then. Null: as the latest reading has them.
        private IReadOnlyList<ScreenText>? _texts;

        // When the step acted: the app gets the pause from then on, while the screenshot (of before) is covered and saved.
        private TimeSpan? _acted;

        // What went another way than planned, for StepResult.Detour.
        private string? _detour;

        // The model gave no answer when it was asked once more: it was busy, or didn't find the element any more.
        private bool _noSecondAnswer;

        // What the step is doing now, told with every change of a part.
        private StepPhase _phase;

        // Null when nobody asked for them. Every change makes a new list, so one that was told stays as it was.
        private IReadOnlyList<StepPart>? _parts = !parts ? null
            : [.. StepPart.KindsOf(step).Select(k => new StepPart(k, PartState.Waiting, ""))];

        /// <summary>The last reading, taken after the action, for the step right after this one; null when there is none.</summary>
        public ScreenState? After { get; private set; }

        /// <summary>The address this step typed into a browser's address bar, for the step right after this one; null when it did something else.</summary>
        public TypedAddress? Typed { get; private set; }

        /// <summary>A sentence for the message of a step that isn't done, when it ended on another site than the test's; null otherwise.</summary>
        public string? Elsewhere { get; private set; }

        /// <param name="lastReading">What the step before read last, after its action; null reads the window.</param>
        /// <param name="typed">The address the step before typed.</param>
        public async Task<StepResult> ExecuteAsync(ScreenState? lastReading, TypedAddress? typed)
        {
            // Enter right after an address goes to its site.
            var going = TestSite.IsEnter(step) ? typed : null;

            // Those steps start on another site because they leave it.
            var goesToSite = site is not null && (step is TypeStep { Text: var address } ? site.IsAddressedBy(address) : going is not null && site.IsAddressedBy(going.Site.Host));
            StepOutcome outcome;
            string message;

            // The message without what the model said, when it has that: the model may repeat typed text or what a field holds, and no part shows those.
            string? withoutReason = null;
            var couldTryAnotherWay = false;
            try
            {
                _clock.Start();
                Tell(StepPhase.Reading);
                _screen = await (lastReading is null ? ReadAsync() : WithTextAsync(lastReading)).ConfigureAwait(false);
                if (_parts is not null)
                {
                    // The address bar may already show the site that was only typed.
                    var shown = going?.Before ?? _screen;
                    if (!goesToSite && OtherThanSite(shown) is { } other)
                    {
                        SetPart(StepPartKind.Page, PartState.NotSure, $"{other}, not {site!.Host}");
                    }
                    else
                    {
                        SetPart(StepPartKind.Page, PartState.Done, Place(shown));
                    }
                }

                (outcome, message) = await DoStepAsync().ConfigureAwait(false);
            }
            catch (StepNotDoneException e)
            {
                (outcome, message, withoutReason, couldTryAnotherWay) = (StepOutcome.NotDone, e.Message, e.WithoutReason, e.HasNoPlace && !OnlyLooks(step));
            }
            catch (ModelGaveUpException e)
            {
                (outcome, message, withoutReason) = (StepOutcome.NotDone, e.Message, e.WithoutReason);
            }
            catch (SecretNotFoundException e)
            {
                (outcome, message) = (StepOutcome.NotDone, $"Secret \"{e.SecretName}\" isn't saved. Save it in Settings.");
            }
            catch (InvalidKeyComboException e)
            {
                var hint = step is PressStep { Keys: var keys } && !StepParser.IsCombo(keys)
                    ? $" To press something on the screen, write click {keys}."
                    : "";
                (outcome, message) = (StepOutcome.NotDone, e.Message + hint);
            }
            catch (Exception e) when (CouldntAct(e))
            {
                (outcome, message) = (StepOutcome.NotDone, e.Message);
            }

            EndParts(outcome, withoutReason ?? message);
            var screenshot = await SaveAsync().ConfigureAwait(false);
            if (_acted is { } acted)
            {
                await runner.PauseAsync(ct, since: _clock.Elapsed - acted).ConfigureAwait(false);
            }

            if (outcome == StepOutcome.Done && StateOf(StepPartKind.Check) == PartState.Waiting)
            {
                string? whyNot = null;
                if (going is null)
                {
                    await LookAfterAsync().ConfigureAwait(false);
                    if (DidNothing() is { } nowhere && await TypeElsewhereAsync(nowhere).ConfigureAwait(false) is { } second)
                    {
                        (message, whyNot) = second;
                        screenshot = await SaveAsync().ConfigureAwait(false) ?? screenshot;
                    }
                }
                else if (MeansToOpen(going))
                {
                    (message, whyNot) = await OpenAsync(going, message).ConfigureAwait(false);
                }
                else if (going.OnPage)
                {
                    await LookAfterSearchAsync(going).ConfigureAwait(false);
                }
                else
                {
                    whyNot = await ArriveAsync(going).ConfigureAwait(false);
                }

                if (whyNot is not null)
                {
                    (outcome, message) = (StepOutcome.NotDone, whyNot);
                }
            }

            Typed = AddressTyped();

            // After enter, its own message says where it is.
            if (outcome != StepOutcome.Done && going is null && _screen is { } last && OtherThanSite(last, surely: true) is { } where)
            {
                Elsewhere = runner.Trail.Mask($"VERA is on {where}, not on {site!.Host}.");
            }

            return new StepResult(number, step, outcome, message, screenshot, _clock.Elapsed, [.. _found], _parts)
            {
                Detour = outcome == StepOutcome.Done ? _detour : null,
                CouldTryAnotherWay = couldTryAnotherWay,
            };
        }

        private static bool CouldntAct(Exception e) => e is ActionFailedException or InvalidOperationException or ArgumentException or NotSupportedException
            or UnreadableAnswerException or InputRejectedException or ScreenUnavailableException;

        // The test's own site, typed into a field that was found, while the browser is somewhere else: the step is there to open the site, not to search for it.
        private bool MeansToOpen(TypedAddress typed) => !typed.ByKeys && site is not null && site.IsAddressedBy(typed.Text)
            && site.Match(PlaceNow.Of(typed.Before, IsBrowser)) != SiteMatch.Yes;

        // After enter in a field that was found: when that didn't open the site, the address goes into the address bar, once.
        // Returns the step's message, and why it isn't done; null when it is.
        private async Task<(string Message, string? WhyNot)> OpenAsync(TypedAddress typed, string message)
        {
            await ArriveAsync(typed, firstTry: true).ConfigureAwait(false);
            if (StateOf(StepPartKind.Check) == PartState.Done || After is not { } now)
            {
                return (message, null);
            }

            SetPart(StepPartKind.Check, PartState.Running, "Typing it into the address bar…");
            try
            {
                (_, now) = await GoToAddressBarAsync(typed.Text, now).ConfigureAwait(false);
                await runner.PauseAsync(ct).ConfigureAwait(false);
                _before = await SeeAfterAsync().ConfigureAwait(false) ?? now;
                await adapter.PressKeyAsync("enter", ct).ConfigureAwait(false);
                await runner.PauseAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when ((CouldntAct(e) || e is StepNotDoneException) && !ct.IsCancellationRequested)
            {
                SetPart(StepPartKind.Check, PartState.Failed, "VERA couldn't type it into the address bar");
                return (message, e.Message);
            }

            var whyNot = await ArriveAsync(typed with { Before = now, ByKeys = true, OnPage = false }).ConfigureAwait(false);
            _detour = $"The site didn't open from the first field, so VERA {(StateOf(StepPartKind.Check) == PartState.Done ? "opened it from" : "typed it into")} the address bar.";
            return ($"{message}. The site didn't open from the field its address was typed into, so VERA typed it into the address bar.", whyNot);
        }

        // The step's typing, when it did nothing at all in a field the model chose over another place, or that worked in an earlier run. A field from a second look is never doubted again,
        // and a secret is typed only once.
        private TypeStep? DidNothing() =>
            step is TypeStep type && !GoesByKeys(type) && !string.IsNullOrWhiteSpace(type.Text) && SecretPlaceholder.FindNames(type.Text).Count == 0
            && recorded is null && !_lookedTwice && (_compared?.Other is not null || _found.LastOrDefault()?.FromMemory == true)
            && StateOf(StepPartKind.Check) == PartState.NotSure && _element is { } field && _before is { } before && After is { } after
            && StepEffect.TypedNothing(field, before, after)
                ? type : null;

        // Types into the other place, once. Only typing that did nothing is tried again: a click may have done something nobody sees.
        // Returns the step's message, and why it isn't done; null when there is no better place, and the step stays as it was.
        private async Task<(string Message, string? WhyNot)?> TypeElsewhereAsync(TypeStep type)
        {
            var (first, was, now) = (_element!, _screen, After!);
            _screen = now;
            if (await OtherAsync(type.Target, first, "typing there did nothing").ConfigureAwait(false) is not { } field)
            {
                _screen = was;
                return null;
            }

            Found(field, type.Target);
            runner.Trail.Forget(ProcessId, field);
            _before = now;
            Tell(StepPhase.Acting);
            var message = $"typed into {ElementFinder.Describe(field)} (element {field.Id}). Typing into {ElementFinder.Describe(first)} did nothing, so VERA used this place.";
            try
            {
                await adapter.TypeAsync(ActionTarget.Element(field.Id), type.Text, ct).ConfigureAwait(false);
                await runner.PauseAsync(ct).ConfigureAwait(false);
            }
            catch (Exception e) when (CouldntAct(e) && !ct.IsCancellationRequested)
            {
                EndParts(StepOutcome.NotDone, e.Message);
                return (message, e.Message);
            }

            // On a picture both can be called only by the step's own words, which are the same.
            var (from, to) = (Called(first, type.Target), Called(field, type.Target));
            _detour = Shown(from == to ? "Typing into the first field did nothing, so VERA used another one." : $"Typing into {from} did nothing, so VERA used {to}.");
            EndParts(StepOutcome.Done, message);
            await LookAfterAsync().ConfigureAwait(false);
            return (message, null);
        }

        // An address in a field on the page may be what the tester searches for, so this never stops the test.
        private async Task LookAfterSearchAsync(TypedAddress typed)
        {
            await LookAfterAsync().ConfigureAwait(false);
            if (StateOf(StepPartKind.Check) != PartState.Done || After is not { } now)
            {
                return;
            }

            // One misread letter on a picture makes another site of the right one, but not the one from before.
            var place = PlaceNow.Of(now, IsBrowser);
            if (typed.Site.Match(place) == SiteMatch.No && (!place.FromPicture || place.Host == PlaceNow.Of(typed.Before, IsBrowser).Host))
            {
                SetPart(StepPartKind.Check, PartState.NotSure, $"Searched for {typed.Site.Host}, didn't open it");
            }
        }

        // Reads the window after the action and says whether it had an effect. That never changes how the step went: it is done.
        private async Task LookAfterAsync()
        {
            for (var looks = 0; ; looks++)
            {
                if (await SeeAfterAsync().ConfigureAwait(false) is not { } seen)
                {
                    return;
                }

                var effect = StepEffect.Of(step, _element, _before!, seen, IsBrowser);

                // Without any wait, a step reads once.
                if (effect.State != PartState.NotSure || looks == MoreLooks || runner._wait == TimeSpan.Zero)
                {
                    SetPart(effect.Kind, effect.State, effect.Text);
                    return;
                }

                await Task.Delay(runner.LooksApart, ct).ConfigureAwait(false);
            }
        }

        // Reads the window after enter until the site that was typed is there, or the step's wait is over. A page that is still loading shows the old site,
        // so only then is it still there. When the site was open before, its page may never look different, so that is waited for no longer than usual.
        // Returns why the step isn't done, the only time a look after an action decides that; null when the test goes on.
        // firstTry: another try comes if the site isn't there, so it only looks until the browser went anywhere, and says nothing about another place.
        private async Task<string?> ArriveAsync(TypedAddress typed, bool firstTry = false)
        {
            var start = _clock.Elapsed;
            var from = PlaceNow.Of(typed.Before, IsBrowser);
            var wasThere = typed.Site.Match(from) == SiteMatch.Yes;
            var waitForMove = runner._wait < DefaultWait ? runner._wait : DefaultWait;
            string? lastEnd = null;
            var movedBefore = false;
            while (true)
            {
                if (await SeeAfterAsync().ConfigureAwait(false) is not { } seen)
                {
                    return null;
                }

                var moved = StepEffect.HasMoved(typed.Site, typed.Before, _before!, seen);
                var place = StepEffect.PlaceAfterGoing(from, seen, moved);

                // An error page that was there before and hasn't changed says nothing about this try, until the wait is over.
                var old = place.IsErrorPage && from.IsErrorPage && StepEffect.ShowsSamePage(typed.Before, seen);
                var ownPage = PlaceNow.SameOwnPage(typed.Before, seen);
                var arrived = StepEffect.OfGoing(typed.Site, from, place, moved && !old, ownPage);

                // Another site may only be passed through: it counts once it was there twice in a row, and so does an error or a warning.
                // The site from before never ends the wait: what changed on it may be an ad, while the new one is still loading.
                var end = !old && (place.IsErrorPage || place.Host != from.Host) ? place.Host : null;
                if (arrived.State == PartState.Done || (end is not null && end == lastEnd)
                    || (firstTry && moved && movedBefore)
                    || _clock.Elapsed - start >= (firstTry || (wasThere && !moved) ? waitForMove : runner._wait))
                {
                    if (firstTry && arrived.State != PartState.Done)
                    {
                        return null;
                    }

                    if (arrived.State == PartState.Done)
                    {
                        await SettleAsync(seen).ConfigureAwait(false);
                    }

                    SetPart(arrived.Kind, arrived.State, arrived.Text);
                    return arrived.State != PartState.Failed ? null
                        : runner.Trail.Mask($"VERA couldn't get to {typed.Site.Host}.{WhereItIs(place, ownPage)}");
                }

                (lastEnd, movedBefore) = (end, moved);
                await Task.Delay(runner.LooksApart, ct).ConfigureAwait(false);
            }
        }

        // One misread letter makes another site of a line read off a picture, so then the message doesn't name it.
        private static string WhereItIs(PlaceNow place, string? ownPage) =>
            place.IsErrorPage ? " The browser shows an error."
            : place.FromPicture ? ""
            : $" It is still on {place.Host ?? ownPage}.";

        // The address of a slow page is there before the page is, and the next step starts from the last reading: looks until something is on the page and
        // two readings are alike. The site is open whatever they show.
        private async Task SettleAsync(ScreenState seen)
        {
            var isSettled = runner._wait == TimeSpan.Zero;
            for (var looks = 0; looks < LooksToSettle && !isSettled; looks++)
            {
                await Task.Delay(runner.LooksApart, ct).ConfigureAwait(false);
                if (await SeeAfterAsync().ConfigureAwait(false) is not { } now)
                {
                    return;
                }

                isSettled = !PlaceNow.IsPageEmpty(now) && StepEffect.ShowsSamePage(seen, now);
                seen = now;
            }
        }

        // One reading after the action, kept for the next step. Null when the window can't be read, which the Check part then says.
        private async Task<ScreenState?> SeeAfterAsync()
        {
            _phase = StepPhase.Reading;
            SetPart(StepPartKind.Check, PartState.Running, "Looking at what changed…");
            try
            {
                After = await ReadWindowAsync().ConfigureAwait(false);

                // On the picture a field has no value of its own: what is in it is read there. A typed secret isn't compared.
                return step is TypeStep type && SecretPlaceholder.FindNames(type.Text).Count == 0 && _element?.Source == ElementSource.Vision
                    ? await ScreenTextReading.AddAsync(runner.TextReader, After, ct, listLines: false).ConfigureAwait(false)
                    : After;
            }
#pragma warning disable CA1031 // Whatever is wrong with the window now, the next step reads it again and says so.
            catch (Exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                After = null;
                SetPart(StepPartKind.Check, PartState.NotSure, "VERA can't see the window now");
                return null;
            }
        }

        // The site this step typed the address of, and where it went. Without the parts nobody looks whether a site opened.
        private TypedAddress? AddressTyped()
        {
            if (_parts is null || !IsBrowser || step is not TypeStep type || TestSite.TypedBy(type) is not { } typed || _before is not { } before)
            {
                return null;
            }

            var byKeys = GoesByKeys(type);
            return byKeys || _element is not null
                ? new TypedAddress(typed, type.Text, before, byKeys, OnPage: !byKeys && PlaceNow.OnPage(before)(_element!))
                : null;
        }

        private void Tell(StepPhase phase)
        {
            _phase = phase;
            if (phase == StepPhase.Acting)
            {
                _before ??= _asRead;
            }

            var told = phase switch
            {
                StepPhase.Reading when StateOf(StepPartKind.Page) == PartState.Waiting => SetPart(StepPartKind.Page, PartState.Running, "Reading the window…"),
                StepPhase.Finding => SetPart(StepPartKind.Find, PartState.Running, Looking),
                StepPhase.Waiting when StateOf(StepPartKind.Find) is PartState.Waiting or PartState.Running => SetPart(StepPartKind.Find, PartState.Running, Looking),
                StepPhase.Waiting when OnlyLooks(step) => SetPart(StepPartKind.Check, PartState.Running, "Checking…"),
                StepPhase.Acting => SetPart(StepPartKind.Do, PartState.Running, StepPart.Doing(step)),
                _ => false,
            };
            if (!told)
            {
                Report();
            }
        }

        private void Report() => activity?.Report(new StepActivity(number, step, _phase, _parts));

        private const string Looking = "Looking for it…";
        private const string TheText = "the text";

        private static bool OnlyLooks(StepCommand step) => step is ExpectShownStep or ExpectGoneStep or ExpectContainsStep or ExpectTitleStep;

        private PartState? StateOf(StepPartKind kind) => _parts?.FirstOrDefault(p => p.Kind == kind)?.State;

        // Every change of a part goes through here, so its text never shows a typed secret or a full address. False when nothing changed, or the step has no such part.
        // The parts after one that runs or failed wait: scrolling to an element looks for it again after each scroll.
        private bool SetPart(StepPartKind kind, PartState state, string text)
        {
            if (_parts?.FirstOrDefault(p => p.Kind == kind) is not { } old)
            {
                return false;
            }

            var part = new StepPart(kind, state, Shown(text)) { Note = kind == StepPartKind.Find && state == PartState.Done ? OtherPlace() : null };
            if (part == old)
            {
                return false;
            }

            _parts = [.. _parts.Select(p => p.Kind == kind ? part
                : p.Kind > kind && state is PartState.Running or PartState.Failed ? new StepPart(p.Kind, PartState.Waiting, "")
                : p)];
            Report();
            return true;
        }

        private string Shown(string text) => PageAddresses.CutToSites(runner.Trail.Mask(text));

        // The model writes "would search", "it would search" or "search".
        [GeneratedRegex(@"^((it|this|that)\s+)?(would|will)\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
        private static partial Regex Would();

        // The place the model compared and didn't choose, e.g. "Not the search box in the page: that would search Google".
        private string? OtherPlace()
        {
            if (_compared?.Other is not { } other)
            {
                return null;
            }

            var would = Would().Replace(other.Would.Trim().TrimEnd('.'), "");
            return Shown(would.Length == 0 ? $"Not {Lower(other.What)}" : $"Not {Lower(other.What)}: that would {Lower(would)}");

            // Not the first letter of "URL bar".
            static string Lower(string words)
            {
                words = words.Trim().TrimEnd('.');
                return words is [var first, var second, ..] && !char.IsUpper(second) ? $"{char.ToLowerInvariant(first)}{words[1..]}" : words;
            }
        }

        private bool MeansAddressBar(string description) => IsBrowser && UiKnowledge.MeansAddressBar(description);

        private bool IsBrowser => appName is not null && runner.Knowledge?.IsBrowser(appName) == true;

        // The site in a browser, the window's title in another app.
        private string Place(ScreenState screen)
        {
            var shown = PlaceNow.Of(screen, IsBrowser).Shown;
            return string.IsNullOrWhiteSpace(shown) ? "a window without a title" : shown;
        }

        // Where a reading is when that isn't the test's site; null when it is, when nobody can tell, or when nobody asked for the parts.
        private string? OtherThanSite(ScreenState screen, bool surely = false) =>
            _parts is null || site is null || !IsBrowser ? null
            : surely ? PlaceNow.SurelyOtherThan(site, screen)
            : PlaceNow.OtherThan(site, screen);

        // How the step's search ended. For "is gone", finding nothing is what the step hopes for.
        private void Found(UiElement? element, string description)
        {
            if (element is null)
            {
                SetPart(StepPartKind.Find, step is ExpectGoneStep ? PartState.Done : PartState.NotSure, "not found");
            }
            else
            {
                SetPart(StepPartKind.Find, PartState.Done, Called(element, description));
            }
        }

        // On the picture, a field and a line of text are named by the text seen there, which may be what a field holds: the step's words name them instead.
        // An address bar the system gives no name, or only its content, is called just that.
        private string Called(UiElement element, string description) =>
            MeansAddressBar(description) && element.Role == "Edit" && !HasOwnName(element) ? AddressBarName
            : element.Source == ElementSource.Vision && (!IsDrawnBox(element) || FindElementService.AcceptsText(element))
                ? StepCommand.Quote(description)
                : ElementFinder.Describe(element);

        private static bool HasOwnName(UiElement field) => field.Source == ElementSource.UiTree && !string.IsNullOrWhiteSpace(field.Name)
            && field.Name != field.Value && PageAddresses.HostOf(field.Name) is null;

        // The same in a message, which names elements as Describe does.
        private string CalledIn(string message)
        {
            foreach (var (element, description) in _calledAs)
            {
                message = message.Replace(ElementFinder.Describe(element), Called(element, description), StringComparison.Ordinal);
            }

            return message;
        }

        private void Remember(UiElement? element, string description)
        {
            if (element is not null)
            {
                _calledAs.Add((element, description));
            }
        }

        // What the step's end means for its parts.
        private void EndParts(StepOutcome outcome, string message)
        {
            switch (outcome)
            {
                case StepOutcome.Done when OnlyLooks(step):
                    SetPart(StepPartKind.Check, PartState.Done, StepPart.Did(step));
                    break;

                case StepOutcome.Done when StateOf(StepPartKind.Do) != PartState.Done:
                    SetPart(StepPartKind.Do, PartState.Done, StepPart.Did(step));
                    break;

                case StepOutcome.CheckFailed:
                    SetPart(StepPartKind.Check, PartState.Failed, step switch
                    {
                        ExpectShownStep { Exact: true } => "The text isn't there",
                        ExpectGoneStep { Exact: true } => "The text is still there",

                        // The message says what the element holds.
                        ExpectContainsStep when StateOf(StepPartKind.Find) == PartState.Done => "The text isn't there",
                        ExpectContainsStep contains => CantFind(contains.Target),
                        ExpectShownStep shown => CantFind(shown.Target),
                        _ => CalledIn(message),
                    });
                    break;

                // Between two parts, e.g. when the tester says no to a click, the next one is what didn't happen.
                case StepOutcome.NotDone when (_parts?.FirstOrDefault(p => p.State == PartState.Running) ?? _parts?.FirstOrDefault(p => p.State == PartState.Waiting)) is { } stopped:
                    SetPart(stopped.Kind, PartState.Failed, CalledIn(message));
                    break;
            }
        }

        private async Task<(StepOutcome, string)> DoStepAsync()
        {
            switch (step)
            {
                // On the picture nobody has to find the bar. A bar the system lists is clicked like anything else.
                case ClickStep { Target: var clicksBar } when MeansAddressBar(clicksBar) && KnownAddressBar() is null:
                    SetPart(StepPartKind.Find, PartState.Done, AddressBarName);
                    Tell(StepPhase.Acting);
                    await adapter.PressKeyAsync(AddressBarKeys, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done, $"went to the address bar with {AddressBarKeysShown}");

                case ClickStep click:
                    var button = await UpToDateAsync(await FittingAsync(click.Target).ConfigureAwait(false), click.Target).ConfigureAwait(false);
                    Found(button, click.Target);
                    NeverDo(button);
                    var approvedButton = button;
                    if (approveRisky is not null && RiskyAs(button) is { } riskyButton)
                    {
                        await AskAsync($"click {riskyButton}{WhichPlace()}", $"clicking {riskyButton}").ConfigureAwait(false);
                        button = await AfterAskingAsync(button, click.Target).ConfigureAwait(false);
                    }

                    button = Narrowed(button, click.Target, approvedButton);
                    Found(NameKept(approvedButton, button), click.Target);
                    Tell(StepPhase.Acting);
                    await adapter.ClickAsync(ActionTarget.Element(button.Id), ClickKind.Left, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done, $"clicked {Reported(approvedButton, button)} (element {button.Id})");

                case TypeStep intoBar when GoesByKeys(intoBar):
                    return await TypeIntoAddressBarAsync(intoBar).ConfigureAwait(false);

                case TypeStep type:
                    var field = await FittingAsync(type.Target).ConfigureAwait(false);
                    if (!FindElementService.AcceptsText(field))
                    {
                        throw CantTakeText(field);
                    }

                    field = await UpToDateAsync(field, type.Target).ConfigureAwait(false);
                    Found(field, type.Target);
                    var names = SecretPlaceholder.FindNames(type.Text);
                    if (names.FirstOrDefault(n => runner.ApiKeyNames.Any(k => SecretPlaceholder.SameSecret(k, n))) is { } apiKey)
                    {
                        throw new StepNotDoneException($"\"{apiKey}\" is VERA's model API key, not a test secret. Save the app's own secret in Settings under another name.");
                    }

                    var used = new UsedSecrets(runner.Secrets);
                    var text = await SecretPlaceholder.ResolveAsync(type.Text, used, ct).ConfigureAwait(false);
                    if (names.Count > 0)
                    {
                        var window = _screen is { Elements.Count: > 0 } read ? read.Elements[0].Bounds : null;
                        runner.Trail.Typed(ProcessId, field, used.Values, window, RowOfPlaceholder(field, window));
                    }
                    else
                    {
                        runner.Trail.Forget(ProcessId, field);
                    }

                    Tell(StepPhase.Acting);
                    await adapter.TypeAsync(ActionTarget.Element(field.Id), text, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done, $"typed into {ElementFinder.Describe(field)} (element {field.Id})");

                case PressStep press:
                    if (approveRisky is not null && runner.Rules.IsRiskyKey(press.Keys))
                    {
                        await AskAsync($"press {press.Keys}", $"pressing {press.Keys}").ConfigureAwait(false);
                    }

                    Tell(StepPhase.Acting);
                    await adapter.PressKeyAsync(press.Keys, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done, $"pressed {press.Keys}");

                case ScrollStep scroll:
                    var wholeWindow = ElementFinder.MeansWindow(scroll.Target) && _screen!.Elements.Count > 0;
                    var area = wholeWindow ? _screen!.Elements[0] : await FoundAsync(scroll.Target).ConfigureAwait(false);
                    Found(area, scroll.Target);
                    var (down, right) = scroll.Direction switch
                    {
                        ScrollDirection.Up => (-scroll.Notches, 0),
                        ScrollDirection.Down => (scroll.Notches, 0),
                        ScrollDirection.Left => (0, -scroll.Notches),
                        _ => (0, scroll.Notches),
                    };
                    Tell(StepPhase.Acting);
                    await adapter.ScrollAsync(ActionTarget.Element(area.Id), down, right, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done,
                        $"scrolled {scroll.Direction.ToString().ToLowerInvariant()} {scroll.Notches} in {(wholeWindow ? "the window" : $"{ElementFinder.Describe(area)} (element {area.Id})")}");

                case ScrollUntilStep until:
                    return await ScrollUntilAsync(until).ConfigureAwait(false);

                case DragStep drag:
                    var dragged = await UsableAsync(drag.Source).ConfigureAwait(false);
                    var drop = await FoundAsync(drag.Destination).ConfigureAwait(false);

                    // Waiting for the drop target may have read the window again, so follow the dragged element into that reading.
                    dragged = await FollowAsync(dragged, drag.Source).ConfigureAwait(false)
                        ?? throw new StepNotDoneException($"{ElementFinder.Describe(dragged)} went away while VERA looked for \"{drag.Destination}\".");
                    if (await adapter.HasChangedAsync(dragged.Bounds, ct).ConfigureAwait(false) || await adapter.HasChangedAsync(drop.Bounds, ct).ConfigureAwait(false))
                    {
                        _screen = await ReadAsync().ConfigureAwait(false);
                        dragged = await StillThereAsync(dragged, drag.Source, asked: false).ConfigureAwait(false);
                        drop = await StillThereAsync(drop, drag.Destination, mustBeEnabled: false, asked: false).ConfigureAwait(false);

                        // Waiting for the second one may have read the window again.
                        dragged = await StillThereAsync(dragged, drag.Source, asked: false).ConfigureAwait(false);
                    }

                    if (drop.Id == dragged.Id)
                    {
                        throw new StepNotDoneException($"\"{drag.Source}\" and \"{drag.Destination}\" are both {ElementFinder.Describe(drop)}. Describe two different elements.");
                    }

                    FoundBoth(dragged, drop);

                    // The drop target decides what happens, e.g. a "Trash" or "Delete" area.
                    NeverDo(drop);
                    var (approvedDragged, approvedDrop) = (dragged, drop);
                    if (approveRisky is not null && runner.Rules.IsRisky(drop.Name))
                    {
                        await AskAsync($"drop onto {ElementFinder.Describe(drop)}", $"dropping onto {ElementFinder.Describe(drop)}").ConfigureAwait(false);
                        dragged = await StillThereAsync(dragged, drag.Source).ConfigureAwait(false);
                        drop = await StillThereAsync(drop, drag.Destination, mustBeEnabled: false).ConfigureAwait(false);
                    }

                    (dragged, drop) = (Narrowed(dragged, drag.Source, approvedDragged), Narrowed(drop, drag.Destination, approvedDrop));
                    FoundBoth(NameKept(approvedDragged, dragged), NameKept(approvedDrop, drop));
                    Tell(StepPhase.Acting);
                    await adapter.DragAsync(ActionTarget.Element(dragged.Id), ActionTarget.Element(drop.Id), ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done,
                        $"dragged {Reported(approvedDragged, dragged)} (element {dragged.Id}) to {Reported(approvedDrop, drop)} (element {drop.Id})");

                    void FoundBoth(UiElement source, UiElement destination) =>
                        SetPart(StepPartKind.Find, PartState.Done, $"{Called(source, drag.Source)} and {Called(destination, drag.Destination)}");

                // A right click only opens a menu, so it never asks: the click on the menu's item does. Disabled elements have menus too.
                case RightClickStep rightClick:
                    var rightOne = await FoundAsync(rightClick.Target).ConfigureAwait(false);
                    var clicked = Narrowed(await UpToDateAsync(rightOne, rightClick.Target, mustBeEnabled: false).ConfigureAwait(false), rightClick.Target);
                    Found(clicked, rightClick.Target);
                    Tell(StepPhase.Acting);
                    await adapter.ClickAsync(ActionTarget.Element(clicked.Id), ClickKind.Right, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done, $"right-clicked {ElementFinder.Describe(clicked)} (element {clicked.Id})");

                // A double click acts like a click, so it's checked the same way.
                case DoubleClickStep twice:
                    var target = await UpToDateAsync(await FittingAsync(twice.Target).ConfigureAwait(false), twice.Target).ConfigureAwait(false);
                    Found(target, twice.Target);
                    NeverDo(target);
                    var approvedTarget = target;
                    if (approveRisky is not null && RiskyAs(target) is { } riskyTarget)
                    {
                        await AskAsync($"double click {riskyTarget}{WhichPlace()}", $"double-clicking {riskyTarget}").ConfigureAwait(false);
                        target = await AfterAskingAsync(target, twice.Target).ConfigureAwait(false);
                    }

                    target = Narrowed(target, twice.Target, approvedTarget);
                    Found(NameKept(approvedTarget, target), twice.Target);
                    Tell(StepPhase.Acting);
                    await adapter.ClickAsync(ActionTarget.Element(target.Id), ClickKind.DoubleClick, ct).ConfigureAwait(false);
                    _acted = _clock.Elapsed;
                    return (StepOutcome.Done, $"double-clicked {Reported(approvedTarget, target)} (element {target.Id})");

                case HoverStep hover:
                    var hovered = Narrowed(await FoundAsync(hover.Target).ConfigureAwait(false), hover.Target);
                    Found(hovered, hover.Target);
                    Tell(StepPhase.Acting);
                    await adapter.HoverAsync(ActionTarget.Element(hovered.Id), ct).ConfigureAwait(false);
                    return (StepOutcome.Done, $"hovered over {ElementFinder.Describe(hovered)} (element {hovered.Id})");

                case ExpectShownStep shown:
                    if (ExpectGoneStep.Problem(shown) is { } problem)
                    {
                        throw new StepNotDoneException(problem);
                    }

                    if (shown.Exact)
                    {
                        return await ExactTextShownAsync(shown.Target).ConfigureAwait(false);
                    }

                    var (seen, whyNot) = await WaitForAsync(shown.Target, _ => true, care: ElementFinder.Care.MustMatch).ConfigureAwait(false);
                    Found(seen, shown.Target);
                    return seen is null
                        ? (StepOutcome.CheckFailed, NotFound(shown.Target, whyNot).Message)
                        : (StepOutcome.Done, $"{ElementFinder.Describe(seen)} is shown");

                case ExpectGoneStep gone:
                    return gone.Exact
                        ? await ExactTextGoneAsync(gone.Target).ConfigureAwait(false)
                        : await IsGoneAsync(gone.Target).ConfigureAwait(false);

                case ExpectContainsStep contains:
                    // Blank text is in any text, so for text read off the picture it would pass without a check.
                    bool BlankOnPicture(UiElement e) => e.Source == ElementSource.Vision && string.IsNullOrWhiteSpace(contains.Text);

                    // Text that can't be read won't become readable by waiting.
                    bool Decided(UiElement e) => BlankOnPicture(e) || TextIn(e) is not { } read || Holds(e, read, contains.Text);

                    var (holder, whyMissing) = await (Locating is null
                        ? WaitForAsync(contains.Target, Decided)
                        : WaitForTextAsync(contains.Target, contains.Text, Decided)).ConfigureAwait(false);
                    Found(holder, contains.Target);
                    if (holder is null)
                    {
                        return (StepOutcome.CheckFailed, NotFound(contains.Target, whyMissing).Message);
                    }

                    // A line VERA read is named by its text, which may be the password: then the step's words name it instead.
                    var holderName = MayShowPassword(holder) && !IsDrawnBox(holder)
                        ? StepCommand.Quote(contains.Target)
                        : ElementFinder.Describe(holder);
                    return TextIn(holder) switch
                    {
                        _ when BlankOnPicture(holder) => (StepOutcome.NotDone, "The text to look for is blank, so VERA can't check it on the picture."),
                        null => (StepOutcome.NotDone, $"VERA can't read the text of {holderName}."),
                        var inside when Holds(holder, inside, contains.Text) =>
                            (StepOutcome.Done, $"{holderName} contains {StepCommand.Quote(contains.Text)}"),
                        _ when MayShowPassword(holder) => (StepOutcome.CheckFailed,
                            $"{holderName} doesn't contain {StepCommand.Quote(contains.Text)}."),
                        var inside => (StepOutcome.CheckFailed,
                            $"{holderName} has {StepCommand.Quote(inside.TrimEnd('\r', '\n'))}, which doesn't contain {StepCommand.Quote(contains.Text)}."),
                    };

                case ExpectTitleStep title:
                    while (!_screen!.WindowTitle.Contains(title.Text, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!await ReadAgainAsync().ConfigureAwait(false))
                        {
                            break;
                        }
                    }

                    var windowTitle = _screen.WindowTitle;
                    return windowTitle.Contains(title.Text, StringComparison.OrdinalIgnoreCase)
                        ? (StepOutcome.Done, $"the title contains {StepCommand.Quote(title.Text)}")
                        : (StepOutcome.CheckFailed, $"The title is {StepCommand.Quote(windowTitle)}, which doesn't contain {StepCommand.Quote(title.Text)}.");

                default:
                    throw new NotSupportedException($"VERA can't run \"{step}\" yet.");
            }
        }

        // A typed secret is covered where it was typed, so its field has to be found.
        private bool GoesByKeys(TypeStep type) => MeansAddressBar(type.Target) && SecretPlaceholder.FindNames(type.Text).Count == 0;

        // The address bar the system lists; null when nobody can tell which field it is, and always on the picture, where a field is only a box the model drew.
        private UiElement? KnownAddressBar() => Locating is null ? PlaceNow.AddressBar(_screen!) : null;

        // Neither the model nor what an earlier run found decides where the bar is: an address in a search box on the page is only searched for.
        private async Task<(StepOutcome, string)> TypeIntoAddressBarAsync(TypeStep type)
        {
            var name = AddressBarName;
            SetPart(StepPartKind.Find, PartState.Running, "Going to the address bar…");
            var (how, ready) = await GoToAddressBarAsync(type.Text, _screen!).ConfigureAwait(false);
            (_screen, _asRead, _before) = (ready, ready, ready);
            if (KnownAddressBar() is { } bar)
            {
                name = Called(bar, type.Target);
                _element = bar;
                Remember(bar, type.Target);
                _found.Add(new ElementLookup(type.Target, bar, "The only field that can be the browser's address bar.", false, _screen!.WindowTitle, WindowOf(_screen)));
                runner.Trail.Forget(ProcessId, bar);
            }

            SetPart(StepPartKind.Find, PartState.Done, name);
            Tell(StepPhase.Acting);
            _acted = _clock.Elapsed;
            return (StepOutcome.Done, $"typed into {name}, {how}");
        }

        // Types into the address bar without touching the open page: another site gets a new tab, so nothing on the page is lost. The page's own site stays in its
        // tab, where one may be signed in, but only when the bar visibly has the focus. Returns how, for the message, and the reading before the typing.
        private async Task<(string How, ScreenState Ready)> GoToAddressBarAsync(string text, ScreenState now)
        {
            var byKeys = $"reached with {AddressBarKeysShown}";
            string how;
            ScreenState ready;
            if (PlaceNow.IsEmptyPage(now))
            {
                await adapter.PressKeyAsync(AddressBarKeys, ct).ConfigureAwait(false);
                (how, ready) = (byKeys, now);
            }
            else if (TestSite.Typed(text)?.Match(PlaceNow.Of(now, isBrowser: true)) == SiteMatch.Yes && await FocusesBarAsync(now).ConfigureAwait(false))
            {
                (how, ready) = (byKeys, now);
            }
            else
            {
                (how, ready) = ("in a new tab", await OpenTabAsync(now).ConfigureAwait(false));
            }

            await adapter.TypeAtFocusAsync(text, ct).ConfigureAwait(false);
            if (!await LooksUntilAsync(s => PlaceNow.IsTypedAtTop(s, text)).ConfigureAwait(false))
            {
                await adapter.PressKeyAsync("ctrl+z", ct).ConfigureAwait(false);
                throw new StepNotDoneException("VERA couldn't see the text in the address bar, so it undid the typing and stopped.");
            }

            // Takes away what the browser completed the address with, which is selected: enter would open that page instead.
            await adapter.PressKeyAsync("delete", ct).ConfigureAwait(false);
            return (how, ready);
        }

        // Whether the keys selected the address in the bar. A page that takes them for itself leaves the bar as it was, and so does a bar that had the focus already.
        private async Task<bool> FocusesBarAsync(ScreenState now)
        {
            if (PlaceNow.BarWithSite(now) is not { } bar || now.ScreenshotPng.IsEmpty)
            {
                return false;
            }

            var window = now.Elements[0].Bounds;
            var area = bar.Bounds with { X = bar.Bounds.X - window.X, Y = bar.Bounds.Y - window.Y };
            await adapter.PressKeyAsync(AddressBarKeys, ct).ConfigureAwait(false);
            return await LooksUntilAsync(s => ScreenSimilarity.ChangedShare(now.ScreenshotPng, s.ScreenshotPng, area, window.Width) >= Focused).ConfigureAwait(false);
        }

        // Returns the reading of the new tab. A window without tabs, such as a site opened as an app, leaves the page as it was: then nothing is typed.
        private async Task<ScreenState> OpenTabAsync(ScreenState now)
        {
            await adapter.PressKeyAsync(NewTabKeys, ct).ConfigureAwait(false);
            ScreenState? tab = null;
            return await LooksUntilAsync(s => PlaceNow.IsNewTab(now, tab = s)).ConfigureAwait(false) ? tab!
                : throw new StepNotDoneException("VERA couldn't open a new tab in this window, so it typed nothing.");
        }

        // Reads the window until it shows this, a few times at most. Without any wait, a step reads once.
        private async Task<bool> LooksUntilAsync(Func<ScreenState, bool> shows)
        {
            for (var looks = 0; ; looks++)
            {
                await runner.PauseAsync(ct).ConfigureAwait(false);
                if (shows(await ReadWindowAsync().ConfigureAwait(false)))
                {
                    return true;
                }

                if (looks == MoreLooks || runner._wait == TimeSpan.Zero)
                {
                    return false;
                }

                await Task.Delay(runner.LooksApart, ct).ConfigureAwait(false);
            }
        }

        private string? TextIn(UiElement element) => TextInside.Of(element, _texts is null ? _screen! : _screen! with { Texts = _texts });

        // Text read off the picture may differ from what is typed in quotes and spaces; the system's own value is compared as it is.
        private static bool Holds(UiElement element, string inside, string what) => element.Source == ElementSource.Vision
            ? ExactText.Contains(inside, what)
            : inside.Contains(what, StringComparison.OrdinalIgnoreCase);

        // The message goes into run.json, so what was read off the picture stays out of it when it may be a password.
        private bool MayShowPassword(UiElement element) => element.Source == ElementSource.Vision
            && (ScreenTextReading.KeptBack(_screen!) || _screen!.Texts.Any(t => PasswordWords.Mentions(t.Text)));

        // OCR reads a menu bar as one line: the words the step names are acted on, not the line's middle. Done just before acting, on the latest reading.
        private UiElement Narrowed(UiElement element, string description) => Locating?.Narrow(element, description) ?? element;

        // After the approval, a box matched by place alone may have been narrowed to words outside the box the tester approved, or be read now as
        // something else that is risky ("Send" approved, "Delete account" now): the step stops then, without asking again. What is acted on is checked, after narrowing.
        private UiElement Narrowed(UiElement element, string description, UiElement approved)
        {
            var part = Narrowed(element, description);
            if (!ElementFinder.SameByPlaceOnly(approved, element))
            {
                return part;
            }

            if (!ElementFinder.ClickInside(approved, part))
            {
                throw new StepNotDoneException($"{ElementFinder.Describe(approved)} isn't there any more after the question, so VERA did nothing.");
            }

            return ElementFinder.RenamedToRisky(approved, part, runner.Rules) ? throw new StepNotDoneException(ElementFinder.Renamed(approved, part)) : part;
        }

        // The step says what the tester approved and, for the same place read another way, how the model reads it now.
        private static string Reported(UiElement approved, UiElement acted) => ElementFinder.DescribeActed(approved, acted);

        // The "Find" line keeps the name the tester approved: it says which element was found, not how the model read it later.
        private static UiElement NameKept(UiElement approved, UiElement acted) => ElementFinder.SameByPlaceOnly(approved, acted) ? approved : acted;

        // A field found by the text in it (its placeholder) has only that text's box, and a longer secret typed there shows past it:
        // the row is covered from a little left of the text to as far as a long secret goes (three times the text, at least 320 pixels),
        // half a line higher, so a later picture doesn't show the secret. Never past the window: a button further along the row stays in sight.
        private ScreenRect? RowOfPlaceholder(UiElement field, ScreenRect? window)
        {
            if (window is null || field.Source != ElementSource.Vision
                || !_screen!.Elements.Any(e => e.Id >= 1 && e.Role == VisionRoles.ReadText && e.Bounds == field.Bounds))
            {
                return null;
            }

            const int Margin = 8;
            const int SecretWidth = 320;
            var box = field.Bounds;
            var pad = (box.Height + 3) / 4;
            var left = Math.Min(box.X, Math.Max(window.X, box.X - Margin));
            var right = Math.Max(box.X + box.Width, Math.Min(window.X + window.Width, box.X + box.Width + Math.Max(3 * box.Width, SecretWidth)));
            return new ScreenRect(left, box.Y - pad, right - left, box.Height + (2 * pad));
        }

        // The model may find "Pay now" for "the green button", so the element's own name is checked, not only the step's words.
        private void NeverDo(UiElement element)
        {
            foreach (var called in new[] { element, _firstCalled }.OfType<UiElement>())
            {
                if (proposedByVera && runner.Rules.NeverDoIn(called.Name) is { } never)
                {
                    throw new StepNotDoneException(
                        $"Stopped: VERA doesn't act on {ElementFinder.Describe(called)} (\"{never}\") in steps the AI proposed. Write the step yourself to run it.");
                }
            }
        }

        // The element in the words of the question before a risky click; null when neither its name nor what the model first called it is risky.
        private string? RiskyAs(UiElement element) =>
            runner.Rules.IsRisky(element.Name) ? ElementFinder.Describe(element)
            : _firstCalled is { } first && runner.Rules.IsRisky(first.Name) ? $"{ElementFinder.Describe(element)}, which the AI first called {ElementFinder.Describe(first)}"
            : null;

        // Two places can have the same name, so when the model compared some, the question says in its words which one is meant.
        private string WhichPlace()
        {
            return _compared is { Other: { } other } compared ? $". It means: {Bare(compared.Places[compared.Choice].What)}. Not: {Bare(other.What)}" : "";

            string Bare(string words) => Shown(words.Trim().TrimEnd('.'));
        }

        // Asks in VERA's own window, so the tester only has to type the answer, then reads the app again: what was there before may be gone.
        private async Task AskAsync(string what, string doing)
        {
            if (runner.Front is { } front && asksIn is not null)
            {
                await front.BringBackAsync(asksIn, ct).ConfigureAwait(false);
            }

            if (!await approveRisky!(what).ConfigureAwait(false))
            {
                throw new StepNotDoneException($"Stopped: {doing} wasn't approved.");
            }

            Tell(StepPhase.Reading);
            _screen = await ReadAsync().ConfigureAwait(false);
            await runner.PauseAsync(ct).ConfigureAwait(false);
            _screen = await ReadAsync().ConfigureAwait(false);
        }

        // A menu closes when its app is no longer in front. Then what opened it is done once more, but only for a menu:
        // doing a step twice could otherwise do something twice, e.g. put two of a thing in a cart.
        // Read as a picture, a menu's item is a line of text or a box the model drew, not a MenuItem. Those are on pages too,
        // so they count as a menu's only when a right click or hover opened it: a left click may have put a thing in a cart.
        private async Task<UiElement> AfterAskingAsync(UiElement element, string description)
        {
            if ((element.Role == "MenuItem"
                    || (element.Source == ElementSource.Vision && (element.Role == VisionRoles.ReadText || IsDrawnBox(element)) && opener?.Step is RightClickStep or HoverStep))
                && await FollowAsync(element, description).ConfigureAwait(false) is null
                && opener is { _element: { } opened, _lookedFor: { } openedAs }
                && await FollowAsync(opened, openedAs, opening: true).ConfigureAwait(false) is { IsEnabled: true } again && opener.RiskyAs(again) is null && !opener.MayBeRefused(opened, again))
            {
                NeverDo(again);
                if (opener.Step is HoverStep)
                {
                    await adapter.HoverAsync(ActionTarget.Element(again.Id), ct).ConfigureAwait(false);
                }
                else if (opener.Step is RightClickStep)
                {
                    await adapter.ClickAsync(ActionTarget.Element(again.Id), ClickKind.Right, ct).ConfigureAwait(false);
                }
                else
                {
                    await adapter.ClickAsync(ActionTarget.Element(again.Id), ClickKind.Left, ct).ConfigureAwait(false);
                }

                await runner.PauseAsync(ct).ConfigureAwait(false);
                _clock.Restart();
                do
                {
                    _screen = await ReadAsync().ConfigureAwait(false);
                }
                while (await FollowAsync(element, description).ConfigureAwait(false) is null && await ReadAgainAsync().ConfigureAwait(false));
            }

            return await StillThereAsync(element, description).ConfigureAwait(false);
        }

        // Asked again without the doubt, the model can go back to a pick VERA refused, and that one can have the same name as the one used instead:
        // after a refused pick only what is on the same place counts.
        private bool MayBeRefused(UiElement before, UiElement again) => _refused.Count > 0 && !ElementFinder.SamePlace(before, again);

        // A drop target only has to be there: like FoundAsync, being disabled doesn't matter for it.
        // Asked again on a changed picture, the model may point at something else: only what the tester approved is acted on.
        // asked: false when nobody was asked, and only time went by.
        private async Task<UiElement> StillThereAsync(UiElement element, string description, bool mustBeEnabled = true, bool asked = true)
        {
            _element = await FollowAsync(element, description).ConfigureAwait(false);

            // A page that is drawn again can be without it for a moment. For a box on the picture each look would be a question to the model.
            while (!asked && !IsDrawnBox(element) && _element is null && await ReadAgainAsync().ConfigureAwait(false))
            {
                _element = await FollowAsync(element, description).ConfigureAwait(false);
            }

            var mayBeRefused = _element is not null && MayBeRefused(element, _element);
            if (mayBeRefused)
            {
                // Refused too: drawn on the saved picture's elements, it could make the page look like a web page (SaveAsync).
                _refused.Add(_element!);

                // Not in run.json either: a replay would act on it.
                Settle(description, null, DidntFit);
            }

            if (_element is null || !(_element.IsEnabled || !mustBeEnabled))
            {
                throw new StepNotDoneException(asked ? $"{ElementFinder.Describe(element)} isn't there any more after the question, so VERA did nothing."
                    : $"{ElementFinder.Describe(element)} {(_element is null ? "went away" : "was turned off")} while VERA was looking, so VERA did nothing.") { HasNoPlace = !asked };
            }

            NeverDo(_element);
            return ElementFinder.SameThing(element, _element) && !mayBeRefused
                ? _element
                : throw new StepNotDoneException($"What VERA found changed {(asked ? "after the question" : "while it was looking")} (now {ElementFinder.Describe(_element)}), so it did nothing.");
        }

        // The model can take seconds to answer, and the page goes on meanwhile: when the element's place looks other than in the reading, the window is read once
        // more and the element followed there. Only once, or something that never stays the same, such as a video, would never be clicked.
        private async Task<UiElement> UpToDateAsync(UiElement element, string description, bool mustBeEnabled = true)
        {
            if (!await adapter.HasChangedAsync(element.Bounds, ct).ConfigureAwait(false))
            {
                return element;
            }

            Tell(StepPhase.Finding);
            _screen = await ReadAsync().ConfigureAwait(false);
            return await StillThereAsync(element, description, mustBeEnabled, asked: false).ConfigureAwait(false);
        }

        // The opposite of waiting for an element: waits while it's still there. The model is asked only when the elements changed;
        // read with OCR, on every reading, since an icon can go without the text changing (the adapter answers again for the same picture without the model).
        // Exact text is looked for in what VERA read and in the elements' names and values, on the computer: nothing is sent,
        // and it still works for text the model never sees (#139).
        private async Task<(StepOutcome, string)> ExactTextShownAsync(string text)
        {
            do
            {
                if (ExactText.IsOn(_screen!, text))
                {
                    SetPart(StepPartKind.Find, PartState.Done, TheText);
                    return (StepOutcome.Done, $"{StepCommand.Quote(text)} is shown");
                }
            }
            while (await ReadAgainAsync().ConfigureAwait(false));

            Found(null, text);
            return (StepOutcome.CheckFailed, $"I can't find {StepCommand.Quote(text)} on this screen.");
        }

        private async Task<(StepOutcome, string)> ExactTextGoneAsync(string text)
        {
            // On a page that is still opening, nothing is there yet: that isn't gone.
            await SettleAsync().ConfigureAwait(false);
            do
            {
                if (_screen!.Elements.Count <= 1 && Locating is null)
                {
                    throw new StepNotDoneException(ElementFinder.NoElementsReason);
                }

                if (!ExactText.IsOn(_screen, text))
                {
                    Found(null, text);
                    return (StepOutcome.Done, $"VERA sees no {StepCommand.Quote(text)} on this screen");
                }

                SetPart(StepPartKind.Find, PartState.Done, TheText);
            }
            while (await ReadAgainAsync().ConfigureAwait(false));

            return (StepOutcome.CheckFailed, $"{StepCommand.Quote(text)} is still shown.");
        }

        private async Task<(StepOutcome, string)> IsGoneAsync(string description)
        {
            // On a page that is still opening, nothing is there yet: that isn't gone.
            await SettleAsync().ConfigureAwait(false);
            string? asked = null;
            do
            {
                if (_screen!.Elements.Count <= 1 && Locating is null)
                {
                    throw new StepNotDoneException(ElementFinder.NoElementsReason);
                }

                var seen = ElementFinder.Seen(_screen);
                if (seen != asked || Locating is not null)
                {
                    asked = seen;
                    Tell(StepPhase.Finding);
                    (_element, _) = await AskAsync(_screen, description, ElementFinder.Care.MustBeGone).ConfigureAwait(false);
                    Found(_element, description);
                    if (_element is null)
                    {
                        return (StepOutcome.Done, $"VERA sees no {description} on this screen");
                    }
                }
            }
            while (await ReadAgainAsync().ConfigureAwait(false));

            return (StepOutcome.CheckFailed, $"{ElementFinder.Describe(_element!)} is still shown.");
        }

        // Looks, scrolls the window a little and looks again, until the model sees the element, the page ends, or MaxScrolls.
        // The model is asked only when the elements changed; read with OCR, on every reading.
        private async Task<(StepOutcome, string)> ScrollUntilAsync(ScrollUntilStep until)
        {
            var direction = until.Direction.ToString().ToLowerInvariant();
            var vertical = until.Direction is ScrollDirection.Up or ScrollDirection.Down;
            var sign = until.Direction is ScrollDirection.Down or ScrollDirection.Right ? 1 : -1;
            var notches = FirstNotches;
            string? asked = null;
            var reason = "";
            await SettleAsync().ConfigureAwait(false);
            for (var scrolls = 0; ; scrolls++)
            {
                if (_screen!.Elements.Count == 0)
                {
                    throw new StepNotDoneException(ElementFinder.NoElementsReason);
                }

                var before = _screen;
                var seen = ElementFinder.Seen(before);
                if (seen != asked || Locating is not null)
                {
                    asked = seen;
                    Tell(StepPhase.Finding);
                    (_element, reason) = await AskAsync(before, until.Target, ElementFinder.Care.MustMatch).ConfigureAwait(false);
                    if (_element is not null)
                    {
                        Found(_element, until.Target);
                        SetPart(StepPartKind.Do, PartState.Done, scrolls == 0 ? "no need to scroll" : StepPart.Did(until));
                        if (scrolls == 0)
                        {
                            SetPart(StepPartKind.Check, PartState.Done, "Already in view");
                        }

                        var times = scrolls == 0 ? "without scrolling" : $"after scrolling {direction} {Times(scrolls)}";
                        return (StepOutcome.Done, $"found {ElementFinder.Describe(_element)} {times} (element {_element.Id})");
                    }
                }

                if (scrolls == MaxScrolls)
                {
                    throw StepNotDoneException.Because($"I scrolled {direction} {Times(scrolls)} and can't find {StepCommand.Quote(until.Target)}.", LastAnswer(reason), hasNoPlace: true);
                }

                await ScrollWindowAsync(sign * notches, vertical).ConfigureAwait(false);

                // Same elements in the same places, and the same picture: there is nothing more that way.
                if (ElementFinder.Seen(_screen) == seen && _screen.ScreenshotPng.Span.SequenceEqual(before.ScreenshotPng.Span))
                {
                    throw StepNotDoneException.Because(
                        scrolls == 0
                            ? $"I can't find {StepCommand.Quote(until.Target)}, and the window doesn't scroll {direction}."
                            : $"I scrolled {direction} to the end and can't find {StepCommand.Quote(until.Target)}.",
                        LastAnswer(reason),
                        hasNoPlace: true);
                }

                // Jumped past a part nobody has seen: go half of the way back, then in smaller steps.
                if (notches > 1 && ScrollDistance.Jumped(before, _screen, vertical))
                {
                    var back = notches - (notches / 2);
                    await ScrollWindowAsync(-sign * back, vertical).ConfigureAwait(false);
                    notches -= back;
                    continue;
                }

                notches = ScrollDistance.Next(before, _screen, vertical, sign > 0, notches);
            }
        }

        private async Task ScrollWindowAsync(int notches, bool vertical)
        {
            Tell(StepPhase.Acting);
            await adapter.ScrollAsync(ActionTarget.Element(0), vertical ? notches : 0, vertical ? 0 : notches, ct).ConfigureAwait(false);
            await runner.PauseAsync(ct).ConfigureAwait(false);
            _screen = await ReadAsync().ConfigureAwait(false);
        }

        // A page that is still opening would be scrolled before its top is there. Waits until two readings show the same; no model call.
        // Read with OCR, the text alone can stay the same while an icon or a spinner changes, so the pictures are compared;
        // an animation never stops, so then it waits at most SettleCap or SettleReads more readings, not the whole wait.
        private async Task SettleAsync()
        {
            var started = _clock.Elapsed;
            var reads = 0;
            ScreenState before;
            do
            {
                before = _screen!;
                if (Locating is not null && (reads++ == SettleReads || _clock.Elapsed - started >= SettleCap))
                {
                    return;
                }
            }
            while (await ReadAgainAsync().ConfigureAwait(false) && !Settled(before, _screen!));
        }

        private bool Settled(ScreenState before, ScreenState now) => Locating is null || before.ScreenshotPng.IsEmpty || now.ScreenshotPng.IsEmpty
            ? ElementFinder.Seen(now) == ElementFinder.Seen(before)
            : ScreenSimilarity.AlmostSame(before.ScreenshotPng, now.ScreenshotPng, ScreenSimilarity.DefaultThreshold);

        private static string LastAnswer(string reason) => reason.Length == 0 ? "" : $"The model's last answer: {reason}";

        private static string Times(int count) => count == 1 ? "once" : string.Create(CultureInfo.InvariantCulture, $"{count} times");

        // The element the model picks for the description, waiting for the app until it's there and ready; or why there is none, in the model's words or VERA's.
        // The model is asked only when the window's elements changed since it was last asked; read with OCR, on every reading, since an icon can come
        // without the text changing. The element it found is followed without it.
        private async Task<(UiElement? Element, string Reason)> WaitForAsync(string description, Func<UiElement, bool> ready, ElementFinder.Care care = ElementFinder.Care.Act)
        {
            UiElement? element = null;
            string? asked = null;
            var reason = "";
            _lookedFor = description;
            do
            {
                if (element is not null)
                {
                    element = await FollowAsync(element, description, care).ConfigureAwait(false);
                }

                // Read with OCR, the adapter answers the same question on the same picture without the model, so it is just asked again.
                var seen = Locating is null ? ElementFinder.Seen(_screen!) : null;
                if (element is null && (seen is null || (_screen!.Elements.Count > 1 && seen != asked)))
                {
                    asked = seen;
                    Tell(StepPhase.Finding);
                    (element, reason) = await AskAsync(_screen!, description, care).ConfigureAwait(false);
                }

                if (element is not null && ready(element))
                {
                    break;
                }

                // Its text isn't there yet: from here on the step waits for that, not for the element.
                if (element is not null && step is ExpectContainsStep)
                {
                    Found(element, description);
                }
            }
            while (await ReadAgainAsync().ConfigureAwait(false));

            _element = element;

            // Nothing to look at is not a failed check: the window may be minimized or its elements can't be read.
            // Read with OCR, a window may just have no text (only icons, a login splash): the model was asked anyway.
            if (_screen!.Elements.Count <= 1 && Locating is null)
            {
                throw new StepNotDoneException(ElementFinder.NoElementsReason);
            }

            return (element, reason);
        }

        private static string CantFind(string description) => $"I can't find {StepCommand.Quote(description)} on this screen.";

        private static StepNotDoneException NotFound(string description, string reason) => StepNotDoneException.Because(CantFind(description), reason, hasNoPlace: true);

        // Waits for text in an element of a window read with OCR. A blinking cursor is enough for a new picture, and a new picture has no boxes and no answers from
        // the one before. So the last answer is kept while the page looks the same (SamePage), but only to know when to ask again: numbers don't count there, so
        // another row's number may now be where the element was. The check passes only from an answer about that very reading.
        // The model is asked at the start, when the text appears, and about the last reading if the page changed: at most three times. Then the wait goes on without it.
        private async Task<(UiElement? Element, string Reason)> WaitForTextAsync(string description, string text, Func<UiElement, bool> decided)
        {
            const int MostQuestions = 3;
            var questions = 0;

            // The last answer, as run.json records it, and the page it is about. Why the last question got none.
            ElementLookup? last = null;
            ScreenState? page = null;
            string? noAnswer = null;

            // Of the latest reading: whether a question about it was answered (null when none was asked), whether it is still the page of the last answer,
            // and where that answer's element is on it.
            bool? answered;
            SamePage? same;
            UiElement? kept;
            _lookedFor = description;
            do
            {
                answered = null;
                same = page is null ? null : SamePage.Of(page, _screen!);
                kept = same is null || last?.Element is not { } found ? null
                    : IsDrawnBox(found) ? Moved(found, WindowOf(page!)!, WindowOf(_screen!)!)
                    : same.Line(found);
                _texts = same?.Texts;

                if (questions == 0 || (questions == 1 && same is null && ExactText.IsOn(_screen!, text)) || (questions < MostQuestions && HasText(kept)))
                {
                    answered = await AskedAsync().ConfigureAwait(false);
                    if (answered == true && last!.Element is { } here)
                    {
                        if (decided(here))
                        {
                            break;
                        }

                        Found(here, description);
                    }
                }
            }
            while (await ReadAgainAsync().ConfigureAwait(false));

            if (answered is null && kept is null && questions < MostQuestions)
            {
                answered = await AskedAsync().ConfigureAwait(false);
            }

            // Not asked about this reading, the last answer can still say that the text isn't there: on the same page, and not in the element's place.
            var stillWithout = answered is null && same is not null && (kept is null ? last!.Element is null : !HasText(kept));
            if (answered != true && !stillWithout)
            {
                noAnswer ??= $"It asked the AI {Times(questions)}, and then the page changed again.";
                _element = null;
                _found[^1] = new ElementLookup(description, null, noAnswer, WindowTitle: _screen!.WindowTitle, Window: WindowOf(_screen));

                // Found on an earlier page only: it's the search that didn't end, not the check.
                SetPart(StepPartKind.Find, PartState.Running, Looking);
                throw StepNotDoneException.Because($"VERA can't tell where {StepCommand.Quote(description)} is on the page as it is now.", noAnswer);
            }

            // A box is put in this reading like any box the model drew, so what is typed in it is covered in the saved picture.
            _element = answered == true ? last!.Element
                : kept is not null && IsDrawnBox(kept) ? PutBack(_screen!, last!.Element!, WindowOf(page!)!).Element
                : kept;
            _found[^1] = last!;
            Settle(description, _element);
            return (_element, last!.Reason);

            bool HasText(UiElement? element) => element is not null && TextIn(element) is { } read && Holds(element, read, text);

            // Whether there is an answer about the latest reading. The first question's exceptions end the step. After a later one the wait goes on: the page may change again.
            async Task<bool> AskedAsync()
            {
                // What a replay or the app's memory knows costs no question.
                if (WithoutAsking(_screen!, description) is null)
                {
                    questions++;
                }

                _texts = null;
                Tell(StepPhase.Finding);
                try
                {
                    var (element, reason) = await AskAsync(_screen!, description, ElementFinder.Care.Act).ConfigureAwait(false);

                    // Found, but not in the reading: that isn't "not there".
                    noAnswer = element is null && reason == ElementFinder.LostReason ? reason : null;
                }
                catch (Exception e) when (questions > 1 && e is ModelGaveUpException or UnreadableAnswerException or InvalidOperationException)
                {
                    noAnswer = e.Message;
                }

                if (noAnswer is not null)
                {
                    return false;
                }

                (last, page) = (_found[^1], _screen);
                return true;
            }
        }

        private static UiElement Moved(UiElement element, ScreenRect from, ScreenRect to) =>
            element with { Bounds = element.Bounds with { X = element.Bounds.X + to.X - from.X, Y = element.Bounds.Y + to.Y - from.Y } };

        // Waits a little and reads the window again; false once the step has waited long enough.
        private async Task<bool> ReadAgainAsync()
        {
            if (_clock.Elapsed >= runner._wait)
            {
                return false;
            }

            Tell(StepPhase.Waiting);
            await Task.Delay(runner.ReadEvery, ct).ConfigureAwait(false);
            _screen = await ReadAsync().ConfigureAwait(false);
            return true;
        }

        // An element to scroll in, drop on or hover over: found. Being disabled doesn't matter for these.
        private async Task<UiElement> FoundAsync(string description)
        {
            var (element, reason) = await WaitForAsync(description, _ => true).ConfigureAwait(false);
            return NotText(element ?? throw NotFound(description, reason));
        }

        // The Windows and Mac adapters act only on what the system listed, not on a line of text VERA read.
        private static UiElement NotText(UiElement element) => TextLines.Is(element)
            ? throw new StepNotDoneException(ScreenTextReading.CantActOn(element))
            : element;

        // Every question to the model about an element goes through here, so the run records what it picked (#36).
        // Asked again for the same thing, e.g. after the window changed, the latest answer counts.
        // In a replay (recorded isn't null), the element the first run used is found again without the model; only a check with nothing recorded asks it.
        // doubt: why the last answer didn't fit, for a second look. until: when an answer is no longer waited for, besides the tester's stop.
        private async Task<(UiElement? Element, string Reason)> AskAsync(ScreenState screen, string description, ElementFinder.Care care, string? doubt = null, CancellationToken? until = null)
        {
            var asks = until ?? ct;
            UiElement? element;
            string reason;
            var fromMemory = false;
            _compared = null;

            // A second look is a real question: what VERA found without the model is what didn't fit.
            var looksAgain = doubt is not null;
            _lookedTwice |= looksAgain;

            if (WithoutAsking(screen, description, looksAgain) is { } known)
            {
                (element, reason, fromMemory) = known;
            }
            else if (Locating is { } locating)
            {
                // One question about this element, even when a line of text has its name: two lines may, and the model sees which one is meant.
                (element, reason, _compared) = await ElementFinder.LocateAsync(locating, description, care, wantsField: step is TypeStep, asks, Hint(screen, description, doubt)).ConfigureAwait(false);

                // A box the model drew is only in the adapter's latest reading: the step goes on with that, the secrets hidden again, without a new screenshot.
                if (locating.Latest is { } latest)
                {
                    _screen = runner.Trail.Hide(ProcessId, latest) with { Texts = screen.Texts };
                    var inScreen = element is null ? null : _screen.Elements.FirstOrDefault(e => e.Id == element.Id);
                    if (element is not null && inScreen is null)
                    {
                        // Not in the reading VERA acts on, so not found. For "is gone" not found would pass a check that didn't hold.
                        reason = care == ElementFinder.Care.MustBeGone ? throw new StepNotDoneException(ElementFinder.LostReason) : ElementFinder.LostReason;
                    }

                    element = inScreen;
                }
            }
            else if (!looksAgain && step is (ClickStep or DoubleClickStep or RightClickStep or HoverStep or DragStep or TypeStep)
                && ElementFinder.Named(screen.Elements, description, step is TypeStep ? FindElementService.AcceptsText : _ => true) is { } named)
            {
                (element, reason) = (named, "It is called what the step says.");
            }
            else
            {
                (element, reason, _compared) = await ElementFinder.FindAsync(runner.Llm, screen, target, description, asks, care, Hint(screen, description, doubt)).ConfigureAwait(false);
            }

            _found.RemoveAll(f => f.Description == description);
            _found.Add(new ElementLookup(description, element, reason, fromMemory, screen.WindowTitle, WindowOf(screen)));
            Remember(element, description);
            return (element, reason);
        }

        // What VERA knows about an element without the model: the one the first run used, in a replay; the one remembered for the app; a browser's address bar;
        // the main place to write.
        // Null when the model has to be asked.
        private (UiElement? Element, string Reason, bool FromMemory)? WithoutAsking(ScreenState screen, string description, bool looksAgain = false)
        {
            // A check looks at the screen: a drawn box put back without looking would pass "is shown" for an icon that went away, and fail "is gone".
            // So for a check, a drawn box that isn't in the reading counts as nothing recorded, and the model is asked as for any check.
            var used = recorded?.FirstOrDefault(f => f.Description == description)?.Element;
            var usable = used is not null && (!IsCheck || !ReplaySource.IsDrawnBox(used) || ElementFinder.Same(screen.Elements, ReplaySource.Element(used)) is not null);
            if (usable)
            {
                var known = ReplaySource.Element(used!);
                var element = ElementFinder.Same(screen.Elements, known);
                var resized = false;
                if (element is null)
                {
                    (element, resized) = PutBack(screen, used!);
                }

                var reason = element is not null ? "The element the first run used."
                    : resized ? $"The window's size changed since the first run, so {ElementFinder.Describe(known)} can't be found again without the AI."
                    : $"The {ElementFinder.Describe(known)} the first run used isn't there.";
                return (element, reason, false);
            }

            if (recorded is not null && !IsCheck)
            {
                throw new StepNotDoneException($"The first run found nothing for {StepCommand.Quote(description)}, so there is nothing to replay without the AI.");
            }

            if (!looksAgain && memory?.For(screen.WindowTitle)?.Find(description) is { } remembered
                && ElementFinder.Same(screen.Elements, ReplaySource.Element(remembered)) is { } again)
            {
                // Remembered from a run that passed (#37), and on this screen. Gone from it, the AI is asked, as without memory.
                // A box the model drew is never put back by its place alone: only a replay does that, as recorded.
                return (again, "Found from memory.", true);
            }

            // Read with OCR, the only field in a reading is a box the model drew for something else.
            if (!looksAgain && Locating is null && MeansAddressBar(description) && PlaceNow.AddressBar(screen) is { } bar)
            {
                return (bar, "The only field that can be the browser's address bar.", false);
            }

            return !looksAgain && MainPlace(screen, description) is var (main, why) ? (main, why, false) : null;
        }

        // The app's main place to write, for a step that writes there or checks what is written, when VERA knows where it is in this kind of app; null asks the model.
        // Read with OCR, the elements are lines of text, not fields, so there is nothing to choose from.
        private (UiElement Element, string Reason)? MainPlace(ScreenState screen, string description)
        {
            if (runner.Knowledge is not { } knowledge || appName is null || Locating is not null
                || step is not (TypeStep or ExpectContainsStep))
            {
                return null;
            }

            var app = App(knowledge, screen);
            return knowledge.MeansMainPlace(description, app, types: step is TypeStep) && MainPlaceFinder.Find(screen.Elements, app, knowledge) is { } place ? (place, $"The main place to write in this {app.Name}.") : null;
        }

        // What the model is told besides the description, for a step that clicks or types. A check gets nothing: told what to expect, the model could see
        // what isn't there. The goal comes from the model's sheet, which can repeat what the tester or the app wrote, so a secret typed so far is hidden in it
        // as in everything the model reads.
        private LocateHint? Hint(ScreenState screen, string description, string? doubt = null)
        {
            if (runner.Knowledge is not { } knowledge || step is not (ClickStep or DoubleClickStep or TypeStep))
            {
                return null;
            }

            var advice = FindAdvice.For(Use, description, knowledge, App(knowledge, screen), doubt, screen.Elements);
            return new LocateHint(advice, string.IsNullOrWhiteSpace(goal) ? null : runner.Trail.Mask(goal))
            {
                Typing = step is TypeStep type ? ToTell(type.Text) : null,
                Next = next is null ? null : runner.Trail.Mask((next is TypeStep then ? then with { Text = ToTell(then.Text) } : next).ToString()!),

                // The first answer didn't fit, so this one is worth the wait.
                Careful = doubt is not null,
            };
        }

        // A typed text for the model, without what the tester chose to hide from a model elsewhere: no picture sent to it shows that either.
        // What has a fixed shape, as an email address, is hidden in everything that is sent there.
        private string ToTell(string text) =>
            runner.HideWords is not null && runner.Privacy?.Kinds is { } kinds && (kinds.HasFlag(CoverKinds.Typed) || (kinds.HasFlag(CoverKinds.Numbers) && text.Any(char.IsDigit)))
                ? PersonalData.Hidden
                : runner.Trail.Mask(text);

        private AppKind App(UiKnowledge knowledge, ScreenState screen) => appName is null ? AppKind.Unknown : knowledge.AppOf(appName, screen.WindowTitle);

        // What a click, double click or type step does with its element.
        private StepUse Use => step is TypeStep ? StepUse.Type : StepUse.Click;

        // A check looks at the screen: it never trusts a box put back without looking.
        private bool IsCheck => step is ExpectShownStep or ExpectGoneStep or ExpectContainsStep or ScrollUntilStep;

        // A box the model drew in an earlier run, put back on the latest reading without the model, moved as far as the window moved since.
        // Only when the window is as big as it was: in a window of another size the box may be somewhere else (Resized). Null for anything else.
        // Only when the window is read with OCR: a box isn't in such a reading. When the model lists the elements, a box it didn't list went away.
        private (UiElement? Element, bool Resized) PutBack(ScreenState screen, ElementRecord record) => ReplaySource.IsDrawnBox(record)
            ? PutBack(screen, ReplaySource.Element(record), new ScreenRect(record.WindowX!.Value, record.WindowY!.Value, record.WindowWidth!.Value, record.WindowHeight!.Value))
            : (null, false);

        // was: the window when the box was found.
        private (UiElement? Element, bool Resized) PutBack(ScreenState screen, UiElement box, ScreenRect was)
        {
            if (Locating is not { } locating || WindowOf(screen) is not { } window)
            {
                return (null, false);
            }

            var moved = Moved(box, was, window);
            if (!locating.Remember(moved, was.Width, was.Height))
            {
                return (null, true);
            }

            if (locating.Latest is not { } latest)
            {
                return (null, false);
            }

            _screen = runner.Trail.Hide(ProcessId, latest) with { Texts = screen.Texts };
            return (ElementFinder.Same(_screen.Elements, moved), false);
        }

        // The window on a reading: its element 0, in the elements' own units (on a Retina Mac read as a picture, pixels).
        private static ScreenRect? WindowOf(ScreenState screen) => screen.Elements is [{ Id: 0 } window, ..] ? window.Bounds : null;

        // The element found in an earlier reading, in the latest one. A box the model drew isn't in the reading of a changed picture:
        // the model is asked again where the description is, and the step goes on with the adapter's reading, the secrets hidden again.
        // opening: the element is what an earlier step clicked to open a menu, looked for as that step described it.
        // A replay never asks the model: a drawn box the first run used is put back from its record, and anything else that went missing is gone.
        private async Task<UiElement?> FollowAsync(UiElement element, string description, ElementFinder.Care care = ElementFinder.Care.Act, bool opening = false)
        {
            var before = _screen!;
            UiElement? same;
            if (recorded is not null)
            {
                same = ElementFinder.Same(before.Elements, element);
                if (same is null && (opening || !IsCheck) && (opening ? opener?.FirstRun : recorded)?.FirstOrDefault(f => f.Description == description)?.Element is { } used)
                {
                    same = PutBack(before, used).Element;
                }
            }
            else
            {
                // Told what the first question was told: for what opened a menu, that was the earlier step's question.
                var hint = (opening ? opener : this)?.Hint(before, description);
                (same, _screen) = await ElementFinder.FollowAsync(
                    adapter, before, element, description, care, wantsField: !opening && step is TypeStep, screen => runner.Trail.Hide(ProcessId, screen), ct, hint).ConfigureAwait(false);
            }

            Remember(same, description);
            if (!opening && !ReferenceEquals(_screen, before))
            {
                // Asked again, or put back: the latest answer counts, as for any question about the element.
                var reason = recorded is not null ? "The element the first run used." : same is null ? "Gone after the picture changed." : "Found again after the picture changed.";
                _found.RemoveAll(f => f.Description == description);
                _found.Add(new ElementLookup(description, same, reason, false, _screen!.WindowTitle, WindowOf(_screen)));
            }

            return same;
        }

        // Read with OCR in Pure Computer Vision: the model is asked where each element is, and a window with no text at all can still have it.
        private ILocatingAdapter? Locating => adapter is ILocatingAdapter { CanLocate: true } locating ? locating : null;

        // The element to click or type into: found, and enabled.
        private async Task<UiElement> UsableAsync(string description)
        {
            var (element, reason) = await WaitForAsync(description, e => e.IsEnabled).ConfigureAwait(false);
            if (element is null)
            {
                throw NotFound(description, reason);
            }

            return Ready(element);
        }

        private static UiElement Ready(UiElement element) =>
            element.IsEnabled ? NotText(element) : throw new StepNotDoneException($"{ElementFinder.Describe(element)} is disabled.") { HasNoPlace = true };

        // The element to click or type into, checked against what VERA knows: when the model's pick doesn't fit, it is asked once more and told why.
        // Every click, double click and type gets its element here, before the rules about risky names and secrets, so those are applied to the one that is used.
        private async Task<UiElement> FittingAsync(string description)
        {
            var first = await UsableAsync(description).ConfigureAwait(false);
            if (runner.Knowledge is null)
            {
                return first;
            }

            // An element from an earlier run was checked then, or worked: only typing still looks whether it takes text.
            var fit = Check(first, description);
            if (fit.Doubt is null && recorded is null && _found.LastOrDefault(f => f.Description == description)?.FromMemory != true && NotGreyedOut(fit.Element, description).Count > 0)
            {
                return await PressableAsync(fit.Element).ConfigureAwait(false);
            }

            if (fit.Doubt is null && recorded is null && _compared is { Sure: false, Other: not null })
            {
                return await SureAsync(fit.Element, "another place seems to fit as well").ConfigureAwait(false);
            }

            if (fit.Doubt is not { } doubt || recorded is not null || _found.LastOrDefault(f => f.Description == description)?.FromMemory == true)
            {
                Settle(description, fit.Element);
                return fit.Element;
            }

            // Until the second look settles it, the record says nothing was found: a replay would act on what VERA refused here.
            _refused.Add(first);
            Settle(description, null, DidntFit);
            Tell(StepPhase.Finding);
            var (again, reason) = await AskAsync(_screen!, description, ElementFinder.Care.Act, doubt).ConfigureAwait(false);
            _element = again ?? first;
            if (again is null)
            {
                throw NotSure(doubt);
            }

            Settle(description, null, DidntFit);
            _firstCalled = ElementFinder.SamePlace(first, again) ? first : null;

            // Waited for like the first pick, but never asked about again.
            while (again is { IsEnabled: false } && await ReadAgainAsync().ConfigureAwait(false))
            {
                again = ElementFinder.Same(_screen!.Elements, again);
                Remember(again, description);
            }

            if (again is null)
            {
                throw NotSure(doubt);
            }

            // Still doubted, it is used only when the model, told why, points at the very same place. After a first pick that couldn't be used at all,
            // the model was never told about this doubt. The name doesn't count: two buttons can have the same one.
            // _firstCalled: it pointed there itself; waiting for a disabled pick can find the first one again by its name.
            var second = Check(Ready(again), description);
            if (second.Doubt is { } still && (fit.Blocks || second.Blocks || _firstCalled is null || !ElementFinder.SamePlace(first, second.Element)))
            {
                _refused.Add(second.Element);
                throw fit.Blocks && second.Blocks ? CantTakeText(second.Element) : NotSure(still);
            }

            // The very same box after all.
            if (first.Id == second.Element.Id && first.Bounds == second.Element.Bounds)
            {
                _refused.Clear();
            }

            Settle(description, second.Element, reason);
            return second.Element;

            // The model said itself that another place fits as well, or the picture says so: it thinks once more. Whatever it says then counts, as long as it fits.
            async Task<UiElement> SureAsync(UiElement chosen, string why)
            {
                Settle(description, chosen);
                return await OtherAsync(description, chosen, why).ConfigureAwait(false) ?? chosen;
            }

            // A click on what is greyed out does nothing, and the step would still say it is done. So the tester is told, and a model that gives no second answer,
            // because it is busy, isn't needed when the step says nothing but the name and only one place with that name isn't greyed out.
            async Task<UiElement> PressableAsync(UiElement chosen)
            {
                var used = await SureAsync(chosen, "it looks greyed out, and another place with the same name doesn't").ConfigureAwait(false);
                var instead = NotGreyedOut(used, description);
                if (instead.Count == 0)
                {
                    return used;
                }

                if (_noSecondAnswer && instead is [var only] && FindAdvice.SaysOnly(description, only.Name, runner.Knowledge))
                {
                    _detour = "What VERA found first looks greyed out, so it used the place with the same name that doesn't.";

                    // What the model compared was about the place it chose.
                    (_compared, _firstCalled) = (null, chosen);
                    Settle(description, only, "The only place with this name that doesn't look greyed out.");
                    return only;
                }

                _detour = "What VERA clicked looks greyed out, so the click may have done nothing.";
                return used;
            }

            StepNotDoneException NotSure(string why) => new($"VERA isn't sure what {StepCommand.Quote(description)} is: {why}.") { HasNoPlace = true };
        }

        private Fit Check(UiElement element, string description) => runner.Knowledge is { } knowledge
            ? ElementCheck.Check(element, description, Use, WindowOf(_screen!), App(knowledge, _screen!), knowledge)
            : new Fit(element);

        // The places with the name the step gives that don't look greyed out, when a pick off the picture with that name does; none when it doesn't. The system says
        // itself which of its own elements can't be used, and the example text in an empty field is grey too.
        private IReadOnlyList<UiElement> NotGreyedOut(UiElement element, string description)
        {
            if (element.Source != ElementSource.Vision || runner.Knowledge is not { } knowledge || WindowOf(_screen!) is not { } window
                || Use == StepUse.Type || knowledge.KindOf(element.Role)?.TakesText == true)
            {
                return [];
            }

            var named = (FindAdvice.NamedIn(description, knowledge, _screen!.Elements).FirstOrDefault().Elements ?? []).Where(e => e.Id != element.Id).ToLookup(e => FindAdvice.Holds(element.Bounds, e.Bounds));
            return named[false].Any() && Off(named[true].FirstOrDefault() ?? element) == true ? [.. named[false].Where(e => Off(e) == false)] : [];

            bool? Off(UiElement e) =>
                GreyedOut.Looks(_screen!.ScreenshotPng, e.Bounds with { X = e.Bounds.X - window.X, Y = e.Bounds.Y - window.Y }, window.Width);
        }

        // Asks once more where the element is, for a step that has one already. Null when there is no better answer: then everything is as it was before the question.
        private async Task<UiElement?> OtherAsync(string description, UiElement chosen, string doubt)
        {
            var (screen, compared, told, lookup) = (_screen!, _compared, _parts, _found.FindLast(f => f.Description == description)!);
            Tell(StepPhase.Finding);
            UiElement? again;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(runner._secondLook);
            try
            {
                (again, _) = await AskAsync(screen, description, ElementFinder.Care.Act, doubt, limit.Token).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The first answer can be used, so nothing that goes wrong here may end the test: not a busy model, and not an answer that can't be read.
            catch (Exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                again = null;
            }

            _noSecondAnswer = again is null;
            if (again is { IsEnabled: true } && !TextLines.Is(again) && Check(again, description) is { Doubt: null, Element: var other }
                && !ElementFinder.SamePlace(chosen, other))
            {
                Settle(description, other);
                return other;
            }

            // The reading from before still has the element, with its kind corrected.
            (_screen, _compared, _parts, _element) = (screen, compared, told, chosen);
            Report();
            _found.RemoveAll(f => f.Description == description);
            _found.Add(lookup);
            return null;
        }

        // In run.json instead of the model's reason for a pick VERA refused, which says that it found it.
        private const string DidntFit = "It didn't fit.";

        // Puts the element the step uses, its kind perhaps corrected, in the reading and in what the run records; null records that none was found.
        private void Settle(string description, UiElement? element, string? reason = null)
        {
            if (element is not null)
            {
                _element = element;
                Remember(element, description);
                _screen = _screen! with { Elements = [.. _screen.Elements.Select(e => e.Id == element.Id ? element : e)] };
            }

            var last = _found.FindLastIndex(f => f.Description == description);
            _found[last] = _found[last] with { Element = element, Reason = reason ?? _found[last].Reason, Window = WindowOf(_screen!) };
        }

        // The model picked something else, e.g. Notepad's tab for "notepad": typing there would do nothing useful.
        private static StepNotDoneException CantTakeText(UiElement element) =>
            new($"{ElementFinder.Describe(element)} can't take text. Describe the field or text area to type into.") { HasNoPlace = true };

        // Every reading goes through here: a secret typed earlier in the run is taken out before the model, a message or a screenshot sees it.
        // Text is read only for checks, which may be about plain text: clicking, typing and keys don't need it, and reading takes about 0.2 s.
        private bool ReadsText => step is ExpectShownStep or ExpectGoneStep or ExpectContainsStep or ScrollUntilStep;

        private async Task<ScreenState> ReadAsync() => await WithTextAsync(await ReadWindowAsync().ConfigureAwait(false)).ConfigureAwait(false);

        private async Task<ScreenState> ReadWindowAsync() => runner.Trail.Hide(ProcessId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));

        // The reading the step goes on with. The text is read after the secrets are painted over, so they can't be read back.
        private async Task<ScreenState> WithTextAsync(ScreenState screen)
        {
            _asRead = screen;
            return ReadsText ? await ScreenTextReading.AddAsync(runner.TextReader, screen, ct, listLines: Locating is null).ConfigureAwait(false) : screen;
        }

        private int ProcessId => target.ProcessId ?? 0;

        // The screen the step saw, with its element boxed when there is one.
        // When the text can't be read, the model got no picture: the one saved here stays on this computer, so it shows what VERA knows to cover.
        private async Task<ReadOnlyMemory<byte>> CoveredAsync(ScreenState screen, IReadOnlyCollection<string> hideWords)
        {
            var kinds = runner.Privacy?.Kinds ?? CoverKinds.Default;
            try
            {
                return (await ScreenPrivacy.CoverAsync(screen, kinds, new CoverTools(hideWords, runner.TextReader, runner.Pictures), ct).ConfigureAwait(false)).ScreenshotPng;
            }
            catch (PrivacyCheckUnavailableException)
            {
                return ScreenPrivacy.Cover(screen, hideWords, kinds).ScreenshotPng;
            }
        }

        private async Task<string?> SaveAsync()
        {
            if (_screen is null || _screen.ScreenshotPng.IsEmpty)
            {
                return null;
            }

            // Left in, a refused button would make a page the step writes in look like a web page, whose text isn't covered.
            // Done here, not when it is refused: every later reading of the same picture has it again.
            // Only a box drawn for this step's question: in a list of the window's elements the refused one is there whatever the step looks for.
            // A field or text area stays: what is typed in it is covered because it is in the list.
            if (Locating is not null && _refused.Count > 0)
            {
                _screen = _screen with
                {
                    Elements = [.. _screen.Elements.Where(e => !IsDrawnBox(e) || FindElementService.AcceptsText(e) || !_refused.Exists(r => r.Id == e.Id && r.Bounds == e.Bounds))],
                };
            }

            // For a model elsewhere the picture is covered like the model's (#31): the tester looks here for the black boxes.
            var shown = runner.HideWords is { } hideWords ? await CoveredAsync(_screen, hideWords).ConfigureAwait(false) : _screen.ScreenshotPng;
            var png = _element is not null && _screen.Elements.Count > 0
                ? ElementHighlight.DrawBox(shown, _screen.Elements[0].Bounds, _element.Bounds)
                : shown.ToArray();
            var path = Path.Combine(folder, $"{number:00}.png");
            await File.WriteAllBytesAsync(path, png, ct).ConfigureAwait(false);
            return path;
        }
    }

    // What a run remembers, by the window's title when each element is looked for: in a browser every site has its own memory,
    // whichever page the tester picked the browser on (#37). Titles that come to the same memory ("Inbox (3)", "Inbox (4)") share one.
    private sealed class Memories(string directory, string app, UiKnowledge knowledge)
    {
        private readonly bool _isBrowser = knowledge.IsBrowser(app);
        private readonly Dictionary<string, AppMemory> _open = new(StringComparer.Ordinal);

        public AppMemory? For(string windowTitle)
        {
            var title = _isBrowser ? knowledge.WithoutBrowser(windowTitle) : windowTitle;
            if (AppMemory.Key(app, title, _isBrowser) is not { } key)
            {
                return null;
            }

            if (!_open.TryGetValue(key, out var memory))
            {
                _open[key] = memory = AppMemory.Open(directory, app, title, _isBrowser)!;
            }

            return memory;
        }
    }

    /// <summary>Where runs are saved, one folder each.</summary>
    public string OutputDirectory => outputDirectory;

    private ILlmClient Llm => llm;

    private ISecretStore Secrets => secrets;

    private IFrontWindow? Front => front;

    private IReadOnlyCollection<string> ApiKeyNames => apiKeyNames ?? [];

    // For what a model wrote and is about to be kept, e.g. its task sheet.
    internal string Mask(string text) => Trail.Mask(text);

    private SecretTrail Trail { get; } = trail ?? new SecretTrail();

    private ITextReader? TextReader => textReader;

    private IReadOnlyCollection<string>? HideWords => hideWords;

    private PrivacyChoice? Privacy => privacy;

    private IPictureFinder? Pictures => pictures;

    private UiKnowledge? Knowledge => knowledge;

    // Reads each secret once and keeps what it read, so the trail learns the values without asking the store again.
    private sealed class UsedSecrets(ISecretStore store) : ISecretStore
    {
        public List<string> Values { get; } = [];

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            var value = await store.GetAsync(name, ct).ConfigureAwait(false);
            if (value is not null)
            {
                Values.Add(value);
            }

            return value;
        }

        // A run only reads secrets.
        public Task SetAsync(string name, string value, CancellationToken ct) => throw new NotSupportedException();

        public Task DeleteAsync(string name, CancellationToken ct) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListAsync(CancellationToken ct) => store.ListAsync(ct);
    }

    private RiskRules Rules => rules ?? RiskRules.Default;

    // A step VERA can't do; the message is shown to the tester. WithoutReason: the message without the model's own words, for the step's parts.
    private sealed class StepNotDoneException(string message, string? withoutReason = null) : Exception(message)
    {
        public string WithoutReason { get; } = withoutReason ?? message;

        /// <summary>VERA has nothing to act on: it isn't there, or can't be used (<see cref="StepResult.CouldTryAnotherWay"/>).</summary>
        public bool HasNoPlace { get; init; }

        public static StepNotDoneException Because(string what, string reason, bool hasNoPlace = false) => new($"{what} {reason}".TrimEnd(), what) { HasNoPlace = hasNoPlace };
    }
}
