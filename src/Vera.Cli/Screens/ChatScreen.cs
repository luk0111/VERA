using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;
using Vera.Application;
using Vera.Core;
using Vera.Files;
using Vera.Llm;

namespace Vera.Cli.Screens;

/// <summary>
/// Talk with VERA about the selected app: ask about it, find elements, and have it propose steps that the tester then runs, edits or saves.
/// Replies stream in; the session remembers the conversation.
/// </summary>
internal static class ChatScreen
{
    private const string Title = "Start testing an app";
    private const string ExitCommand = "/back";
    private const string ClearCommand = "/clear";
    private const string RefreshCommand = "/refresh";
    private const string ElementsCommand = "/elements";
    private const string TextCommand = "/text";
    private const string StepsCommand = "/steps";
    private const string ReplayCommand = "/replay";
    private const string FindCommand = "/find";
    private const string PreviewCommand = "/preview";

    private enum Proposed
    {
        NotNow,
        Run,
        Edit,
        Save,
    }

    private static readonly Color Neon = new(57, 255, 20);

    // Redrawing on every token flickers
    private static readonly TimeSpan RedrawInterval = TimeSpan.FromMilliseconds(50);

    private static readonly TimeSpan WaitingTick = TimeSpan.FromSeconds(1);

    // From here on the wait is longer than usual, so it says what may be going on and how to stop.
    private static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(10);

    // One chat is open at a time; the panel is redrawn from several places, so the mode is kept here instead of passed along each.
    private static InteractionMode _mode;

    public static async Task ShowAsync(AppSettings settings, RunningApp app, ChatSession session, ChatAppContextReader appReader, FindElementService find, StepRunner runner, VisionPreviewService preview, StepFileStore store, InteractionMode mode)
    {
        _mode = mode;
        // The model was checked before the process list (Ui.EnsureModelReadyAsync), so reading the window is worth it.
        Ui.ShowHeader(settings);
        Ui.Title(Title);
        var readError = await TryReadAppAsync(app, session, appReader);

        Ui.ShowHeader(settings);
        Ui.Title(Title);
        AnsiConsole.Write(SessionPanel(settings, app, session));

        // Shown after the header is drawn again, which clears the screen.
        if (readError is not null)
        {
            ShowError(settings, app, session, readError);
        }

        Ui.ShowNotices(settings);

        AnsiConsole.MarkupLine(
            $"[grey]Say what to test, e.g. [teal]check that searching works[/], and VERA proposes the steps. [teal]find the search button[/] shows where it is, [teal]{StepsCommand}[/] writes, records or loads steps, [teal]{ReplayCommand}[/] plays a saved run again without the AI.[/]");
        AnsiConsole.MarkupLine(
            $"[grey]Type [teal]{RefreshCommand}[/] after the app's window changes, [teal]{ElementsCommand}[/] and [teal]{TextCommand}[/] to see what VERA reads in it, [teal]{PreviewCommand}[/] to save the picture the model would get, [teal]{PrivacyQuestion.Command}[/] to change what is covered on it, [teal]{ClearCommand}[/] to start over or [teal]{ExitCommand}[/] to return to the main menu.[/]");
        AnsiConsole.MarkupLine($"[grey]Attach a text or PDF file: [teal]{Markup.Escape(FileCommand.Usage)}[/][/]");
        AnsiConsole.WriteLine();

        // The steps found or proposed so far, kept for /steps.
        var draft = new Draft();

        // VERA acted in the app, so what the model was told about the window may be old.
        var acted = false;

        // Find in the app and offer what was found as a step; true when VERA clicked or typed.
        async Task<bool> FindAsync(string what)
        {
            var (step, didAct) = await FindInSteps.RunAsync(settings, app, find, what);
            Ui.ShowNotices(settings);
            if (step is not null)
            {
                // Steps VERA proposed and the tester left alone aren't theirs: a found step starts a new list.
                if (!draft.Steps.Own)
                {
                    draft.Steps = new StepChain();
                }

                draft.Steps.Steps.Add(step);
                AnsiConsole.MarkupLine($"[grey]Step {draft.Steps.Steps.Count} >[/] {Markup.Escape(step.ToString())} [grey](type[/] [teal]{StepsCommand}[/] [grey]to see, run or save your steps)[/]");
            }

            return didAct;
        }

        while (true)
        {
            var message = Ask();
            if (message is null)
            {
                continue;
            }

            if (Is(message, ExitCommand))
            {
                if (StepsScreen.MayLose(store, draft.Steps))
                {
                    return;
                }

                continue;
            }

            if (Is(message, ClearCommand))
            {
                session.Reset();
                AnsiConsole.MarkupLine("[grey]Conversation cleared. The model has forgotten everything said so far.[/]");
                AnsiConsole.WriteLine();
                continue;
            }

            if (Is(message, ElementsCommand))
            {
                // Read with OCR, VERA only knows the window's text: the tester asked for everything, so the model lists it, this once.
                if (mode == InteractionMode.Vision && await appReader.ReadsWithOcrAsync(app.Id, app.WindowTitle, app.Window))
                {
                    // Not stoppable with Esc, like /refresh; the model's limit (90 s) still ends it.
                    await ReadAppAsync(settings, app, session, appReader, all: true);
                }

                ShowElements(session.App, session.ElementLimit);
                AnsiConsole.WriteLine();
                continue;
            }

            if (Is(message, TextCommand))
            {
                ShowText(session.App, session.HidesPersonalData);
                AnsiConsole.WriteLine();
                continue;
            }

            if (Is(message, PreviewCommand))
            {
                await PreviewAsync(settings, app, session, preview);
                AnsiConsole.WriteLine();
                continue;
            }

            if (Is(message, PrivacyQuestion.Command))
            {
                await PrivacyQuestion.ChangeAsync(settings, app);
                AnsiConsole.WriteLine();
                continue;
            }

            if (Is(message, RefreshCommand))
            {
                await ReadAppAsync(settings, app, session, appReader, again: true);
                AnsiConsole.Write(SessionPanel(settings, app, session));
                AnsiConsole.WriteLine();
                continue;
            }

            if (Is(message, StepsCommand))
            {
                draft.Steps = await StepsScreen.ShowAsync(settings, app, find, runner, store, draft.Steps, (ran, outcome) => { session.AddRun(ran, outcome); acted = true; }, mode);

                // Finding there can click or type too.
                acted = true;
                ShowSessionAgain(settings, app, session);
                continue;
            }

            if (Is(message, ReplayCommand))
            {
                await ReplayScreen.ShowAsync(settings, app, runner, (ran, outcome) => { session.AddRun(ran, outcome); acted = true; });
                ShowSessionAgain(settings, app, session);
                continue;
            }

            if (FindInSteps.AskedInChat(message) is { } what)
            {
                acted |= await FindAsync(what);
                AnsiConsole.WriteLine();
                continue;
            }

            // A file path in plain words: attach it like /file, then send the whole message as the question.
            // Asked first: the path may only be part of a test ("type C:\x\clients.csv in the box"), and an attached file goes to the model.
            var spotted = FileCommand.IsFileCommand(message) ? null : ChatFilePath.Find(message, File.Exists);
            if (spotted is not null && !AnsiConsole.Confirm($"Attach [teal]{Markup.Escape(spotted.Path)}[/] to the chat?", defaultValue: false))
            {
                spotted = null;
            }

            if (spotted is not null || FileCommand.IsFileCommand(message))
            {
                // With a question, the file is attached and the question is sent as the next message.
                var question = await AttachFileAsync(session, spotted, message);
                if (question is null)
                {
                    AnsiConsole.WriteLine();
                    continue;
                }

                message = question;
            }

            // A mistyped command such as "/refesh" would go to the model, which may pretend it ran.
            if (message.StartsWith('/') && !message.Contains(' ', StringComparison.Ordinal))
            {
                AnsiConsole.MarkupLine(
                    $"[yellow]{Markup.Escape(message)} isn't a command.[/] [grey]Commands: [teal]{RefreshCommand}[/], [teal]{ElementsCommand}[/], [teal]{TextCommand}[/], [teal]{PreviewCommand}[/], [teal]{PrivacyQuestion.Command}[/], [teal]{FindCommand}[/], [teal]{StepsCommand}[/], [teal]{ClearCommand}[/], [teal]{FileCommand.Name}[/], [teal]{ExitCommand}[/].[/]");
                AnsiConsole.WriteLine();
                continue;
            }

            // E.g. the tester switched to another browser tab: read the window again so the model answers about the new page.
            if (session.App is { } last && appReader.TitleChanged(last))
            {
                await ReadAppAsync(settings, app, session, appReader);
                AnsiConsole.MarkupLine(
                    $"[grey]The window changed to[/] [teal]{Markup.Escape(session.App?.WindowTitle ?? "")}[/][grey], VERA read it again:[/] {WindowSummary(session.App)}");
            }

            // The title is often the same after VERA clicked or typed. A first read that failed (e.g. the model's quota) is tried again too.
            else if (acted || session.App is null)
            {
                await ReadAppAsync(settings, app, session, appReader);
            }

            acted = false;
            if (await AskForStepsAsync(settings, app, session, message, onFind: async what => acted |= await FindAsync(what)) is { } proposal)
            {
                acted |= await OfferStepsAsync(settings, app, session, appReader, find, runner, store, draft, proposal);
            }
        }
    }

    // Sends a message and reads the steps in the reply; null when the reply was stopped or failed. `stopped` also stops it, e.g. Esc between batches.
    private static async Task<StepProposal?> AskForStepsAsync(AppSettings settings, RunningApp app, ChatSession session, string message, Func<string, Task>? onFind = null,
        CancellationToken stopped = default)
    {
        var reply = await StreamReplyAsync(settings, app, session, message, stopped);
        AnsiConsole.WriteLine();
        if (reply is null)
        {
            return null;
        }

        // The model asked to show where something is: do what a typed "find the X" does.
        if (onFind is not null && ChatFind.FromReply(reply) is { } what)
        {
            await onFind(what);
        }

        var proposal = StepProposal.Read(reply, settings.ApiKeyNames, settings.Rules);
        if (proposal.Problem is not { } problem)
        {
            return proposal;
        }

        // JSON in the conversation makes the next JSON more likely.
        if (StepProposal.IsActionJson(reply))
        {
            session.ForgetLastReply();
        }

        // Once: without hearing why, the model writes the same steps again.
        AnsiConsole.MarkupLine($"[grey]VERA's steps can't be used: {Markup.Escape(problem)} Asking VERA to correct them…[/]");
        reply = await StreamReplyAsync(settings, app, session, ChatSession.StepsRefusedNote(problem), stopped);
        AnsiConsole.WriteLine();
        return reply is null ? null : StepProposal.Read(reply, settings.ApiKeyNames, settings.Rules);
    }

    // Shows the steps the model proposed; only the tester can run them. True when VERA acted in the app.
    // The proposal becomes the steps /steps opens, unless the tester has steps of their own there.
    private static async Task<bool> OfferStepsAsync(
        AppSettings settings, RunningApp app, ChatSession session, ChatAppContextReader appReader, FindElementService find, StepRunner runner, StepFileStore store, Draft draft,
        StepProposal proposal)
    {
        if (proposal.Problem is { } problem)
        {
            AnsiConsole.MarkupLine($"[yellow]VERA's steps still can't be used: {Markup.Escape(problem)}[/] [grey]Say it another way, or write them with[/] [teal]{StepsCommand}[/][grey].[/]");
            AnsiConsole.WriteLine();
            return false;
        }

        if (proposal.Steps.Count == 0)
        {
            return false;
        }

        var steps = proposal.Steps;
        var chain = StepChain.Proposed(steps);
        if (!draft.Steps.Unsaved)
        {
            draft.Steps = chain;
        }

        StepsScreen.ShowSteps(steps);
        ShowLookWarning(proposal.ToLookAt(settings.Rules));
        if (proposal.More)
        {
            AnsiConsole.MarkupLine(
                "[grey]After these steps VERA reads the app again and writes the next ones. They run without asking you again, unless one may send, change or delete something or type a saved secret; risky clicks still ask, and Esc stops.[/]");
        }
        else if (!proposal.ChecksSomething)
        {
            WarnNoCheck();
        }

        var acted = false;
        while (true)
        {
            AnsiConsole.WriteLine();
            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<Proposed>()
                    .Title(acted ? "What next?" : "Do you want to test this?")
                    .HighlightStyle(Ui.Highlight)
                    .AddChoices(Enum.GetValues<Proposed>())
                    .UseConverter(p => p switch
                    {
                        Proposed.Run => acted ? "Run them again" : $"Run them in {Markup.Escape(app.Name)}",
                        Proposed.Edit => "Edit them",
                        Proposed.Save => "Save them",
                        _ => acted ? "Back to the chat" : "Not now",
                    }));
            switch (choice)
            {
                case Proposed.Run:
                    acted = true;
                    if (proposal.More)
                    {
                        // From here on the steps of every batch are the steps: run again, edit and save use them all.
                        proposal = await RunInBatchesAsync(settings, app, session, appReader, runner, proposal);
                        if (proposal.Steps.Count > steps.Count)
                        {
                            steps = proposal.Steps;
                            var replaced = draft.Steps == chain;
                            chain = StepChain.Proposed(steps);
                            if (replaced || !draft.Steps.Unsaved)
                            {
                                draft.Steps = chain;
                            }
                        }
                    }
                    else if (await StepsScreen.RunAsync(settings, app, runner, steps, proposed: true) is { } result)
                    {
                        session.AddRun(steps, result);
                        if (result.Verdict == Verdict.Failed)
                        {
                            await ReplayScreen.OfferAsync(settings, app, runner, result, session.AddRun);
                        }
                    }

                    break;
                case Proposed.Edit:
                    // The edited steps take the place of the ones the chat holds.
                    if (draft.Steps != chain && !StepsScreen.MayLose(store, draft.Steps, "Replace them with VERA's steps?", "Replace them (yours are lost)", "Keep mine"))
                    {
                        break;
                    }

                    draft.Steps = await StepsScreen.ShowAsync(settings, app, find, runner, store, chain, session.AddRun, _mode);
                    ShowSessionAgain(settings, app, session);

                    // Finding there can click or type too, not only a run.
                    return true;
                case Proposed.Save:
                    StepsScreen.Save(store, chain);
                    break;
                default:
                    if (!acted && draft.Steps == chain)
                    {
                        AnsiConsole.MarkupLine($"[grey]Type[/] [teal]{StepsCommand}[/] [grey]to run, edit or save them later.[/]");
                    }

                    AnsiConsole.WriteLine();
                    return acted;
            }
        }
    }

    // Runs steps that end with "look again" (#105): after each batch VERA reads the app and asks the model for the next one, until a batch without it,
    // a step not done, or ChatSession.MaxBatches. The tester approved once, so the batches run without asking; the app stays in front between them,
    // so a menu a batch opened stays open. A later batch with a step worth a look waits for the tester first. Esc stops the whole task.
    // Returns every batch's steps as one proposal; More is still set when the last one wanted another look.
    private static async Task<StepProposal> RunInBatchesAsync(
        AppSettings settings, RunningApp app, ChatSession session, ChatAppContextReader appReader, StepRunner runner, StepProposal first)
    {
        var all = new List<StepCommand>();
        var folders = new List<string>();
        var done = 0;
        var verdict = Verdict.Inconclusive;
        var stoppedByTester = false;
        var batch = first;
        var more = first.More;

        // The tester just chose Run, so VERA's window is in front: risky questions are asked there, and it comes back at the end.
        var vera = runner.FrontNow();

        // One watcher for the whole task: between batches the app is in front while VERA reads it and the model writes, and Esc must stop that too.
        using var stop = new CancellationTokenSource();
        var stopKey = await StepsScreen.StartStopKeyAsync(stop);
        try
        {
            for (var round = 1; ; round++)
            {
                // It couldn't start, e.g. the app was closed: the error is shown, and the task didn't pass.
                if (await StepsScreen.RunAsync(settings, app, runner, batch.Steps, proposed: true, askIn: vera, inBatches: true, stopped: stop.Token) is not { } result)
                {
                    verdict = Verdict.Inconclusive;
                    break;
                }

                all.AddRange(batch.Steps);
                more = batch.More;
                session.AddRun(batch.Steps, result);
                folders.Add(result.Folder);
                done += result.Steps.Count(s => s.Outcome == StepOutcome.Done);
                verdict = result.Verdict;
                stoppedByTester = result.StoppedByTester;
                if (result.Verdict != Verdict.Passed || !batch.More)
                {
                    break;
                }

                if (round == ChatSession.MaxBatches)
                {
                    AnsiConsole.MarkupLine($"[yellow]VERA stopped after {ChatSession.MaxBatches} rounds of steps.[/]");
                    verdict = Verdict.Inconclusive;
                    break;
                }

                // A read that failed, e.g. the model's quota ran out, was shown; the next steps would be written for an old picture.
                if (!await ReadAppAsync(settings, app, session, appReader, ct: stop.Token) && !stop.IsCancellationRequested)
                {
                    verdict = Verdict.Inconclusive;
                    break;
                }

                var next = stop.IsCancellationRequested ? null : await AskForStepsAsync(settings, app, session, ChatSession.NextBatchRequest, stopped: stop.Token);
                if (stop.IsCancellationRequested)
                {
                    AnsiConsole.MarkupLine("[yellow]Stopped by you.[/]");
                    (verdict, stoppedByTester) = (Verdict.Inconclusive, true);
                    break;
                }

                if (next is null || next.Problem is not null || next.Steps.Count == 0)
                {
                    AnsiConsole.MarkupLine(next?.Problem is { } problem
                        ? $"[yellow]VERA's next steps can't be used: {Markup.Escape(problem)}[/]"
                        : "[yellow]VERA wrote no next steps.[/]");
                    verdict = Verdict.Inconclusive;
                    break;
                }

                AnsiConsole.MarkupLine("[grey]VERA looked at the app again. Next steps:[/]");
                StepsScreen.ShowSteps(next.Steps);

                // The tester's Run didn't cover steps that may send, change or type a secret: they see them first, in VERA's window. That may close a menu.
                if (next.ToLookAt(settings.Rules) is { Count: > 0 } look)
                {
                    await runner.BringBackAsync(vera);
                    ShowLookWarning(look);
                    if (!AnsiConsole.Confirm("Run these steps?", defaultValue: false) || stop.IsCancellationRequested)
                    {
                        (verdict, stoppedByTester) = (Verdict.Inconclusive, true);
                        break;
                    }
                }

                AnsiConsole.WriteLine();
                batch = next;
            }
        }
        finally
        {
            stopKey?.Dispose();
            await runner.BringBackAsync(vera);
        }

        if (folders.Count == 0)
        {
            return first;
        }

        StepsScreen.ShowVerdict(verdict, stoppedByTester, done, all.Count, folders);
        var steps = first with { Steps = all, More = more };
        if (!steps.More && !steps.ChecksSomething)
        {
            WarnNoCheck();
        }

        return steps;
    }

    private static void ShowLookWarning(IReadOnlyList<int> look)
    {
        if (look.Count > 0)
        {
            AnsiConsole.MarkupLine(
                $"[yellow]Look at step {string.Join(", ", look)} before you run: it may send, change or delete something, or type a saved secret. The AI wrote these steps.[/]");
        }
    }

    private static void WarnNoCheck() =>
        AnsiConsole.MarkupLine("[yellow]No step checks a result, so \"Passed\" would only mean the steps could be done.[/] [grey]Choose Edit to add one, e.g. expect the results list.[/]");

    private static void ShowSessionAgain(AppSettings settings, RunningApp app, ChatSession session)
    {
        Ui.ShowHeader(settings);
        Ui.Title(Title);
        AnsiConsole.Write(SessionPanel(settings, app, session));
        Ui.ShowNotices(settings);
        AnsiConsole.MarkupLine("[grey]The conversation goes on: VERA remembers what was said.[/]");
        AnsiConsole.WriteLine();
    }

    // The steps /steps opens: the last ones VERA proposed, or the tester's own.
    private sealed class Draft
    {
        public StepChain Steps { get; set; } = new();
    }

    // Returns the question to send next, or null when there is nothing to send: the tester gave no question, or the file was not attached.
    private static async Task<string?> AttachFileAsync(ChatSession session, FileCommand? spotted, string message)
    {
        var command = spotted;
        if (command is null && !FileCommand.TryParse(message, out command, out var problem))
        {
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(problem)}[/] [grey]Use: {Markup.Escape(FileCommand.Usage)}[/]");
            return null;
        }

        try
        {
            var file = await AnsiConsole.Status()
                .StartAsync("Reading file…", _ => session.AttachFileAsync(command.Path, command.Pages, CancellationToken.None));
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(AttachedFileSummary.Describe(file))}[/]");
            return command.Question;
        }
        catch (FileAccessException e) when (spotted is not null)
        {
            // The path was only spotted in the question, e.g. "test that C:\Apps\foo.exe opens": the question still goes to the model.
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(e.Message)}[/] [grey]Sending your message without the file.[/]");
            return message;
        }
        catch (FileAccessException e)
        {
            ShowErrorPanel(e.Message);
            if (e.Error == FileAccessError.NotFound)
            {
                AnsiConsole.MarkupLine("[grey]A path with spaces needs quotes, for example: /file \"C:\\my folder\\spec.pdf\"[/]");
            }

            return null;
        }
    }

    // The whole reply when it finished; null when it was stopped or failed. `stopped` stops it too, like Ctrl+C.
    private static async Task<string?> StreamReplyAsync(AppSettings settings, RunningApp app, ChatSession session, string message, CancellationToken stopped = default)
    {
        var reply = new StringBuilder();

        // Ctrl+C stops only this reply. The handler is removed when the reply ends, so at the prompt Ctrl+C works as before.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            await AnsiConsole.Live(ReplyPanel(null))
                .AutoClear(true)
                .Overflow(VerticalOverflow.Crop)
                .StartAsync(async ctx =>
                {
                    // The live view draws nothing until it is refreshed, so "thinking…" would stay hidden until the first chunk.
                    ctx.Refresh();
                    var sinceRedraw = Stopwatch.StartNew();
                    var sinceSent = Stopwatch.StartNew();
                    await using var chunks = session.StreamReplyAsync(message, stop.Token).GetAsyncEnumerator(stop.Token);
                    while (true)
                    {
                        // Nothing arrives while the model thinks or its provider is busy: count the seconds, so the screen doesn't look frozen.
                        var next = chunks.MoveNextAsync().AsTask();
                        while (await Task.WhenAny(next, Task.Delay(WaitingTick)) != next)
                        {
                            if (SoFar(reply).Length == 0)
                            {
                                ctx.UpdateTarget(ReplyPanel(null, session.ProviderLabel, sinceSent.Elapsed));
                            }
                        }

                        if (!await next)
                        {
                            break;
                        }

                        reply.Append(chunks.Current);
                        if (sinceRedraw.Elapsed >= RedrawInterval)
                        {
                            // Only steps so far, or maybe JSON (#78), which are not shown here: still thinking.
                            var soFar = SoFar(reply);
                            ctx.UpdateTarget(soFar.Length == 0 ? ReplyPanel(null, session.ProviderLabel, sinceSent.Elapsed) : ReplyPanel(soFar));
                            sinceRedraw.Restart();
                        }
                    }
                });
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The session keeps the user message and adds no assistant message for a stopped reply.
            if (StepProposal.Visible(reply.ToString()) is { Length: > 0 } arrived)
            {
                AnsiConsole.Write(ReplyPanel(arrived));
            }

            AnsiConsole.MarkupLine("[grey](stopped)[/]");
            return null;
        }
#pragma warning disable CA1031 // Any failure of one reply is shown in the chat; the chat itself must stay open.
        catch (Exception e)
#pragma warning restore CA1031
        {
            // Keep what already arrived on screen, then explain what went wrong.
            if (StepProposal.Visible(reply.ToString()) is { Length: > 0 } arrived)
            {
                AnsiConsole.Write(ReplyPanel(arrived));
            }

            ShowError(settings, app, session, e);
            return null;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }

        // The live view is cropped to the window height; print the full reply once it is complete.
        if (string.IsNullOrWhiteSpace(reply.ToString()))
        {
            AnsiConsole.MarkupLine("[grey](no reply, send it again)[/]");
        }
        else if (!StepProposal.IsActionJson(reply.ToString()))
        {
            // Some replies are only steps, without the sentence the model was asked for.
            var text = StepProposal.Visible(reply.ToString());
            AnsiConsole.Write(ReplyPanel(text.Length == 0 ? "Should I test this?" : text));
        }

        // Also after a blank reply: many tokens with no text means the model spent them on hidden reasoning.
        if (session.LastReplyStats is { } stats)
        {
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(FormatStats(stats))}[/]");
        }

        if (session.DroppedForRoom > 0)
        {
            AnsiConsole.MarkupLine($"[grey]The chat got too long for the model, so it no longer sees the {session.DroppedForRoom} oldest messages. Attach a file again with /file if it still needs it, or type /clear to start fresh.[/]");
        }

        SetConnection(settings, app, session, ConnectionState.Connected, "");
        return reply.ToString();
    }

    private static string SoFar(StringBuilder reply)
    {
        var text = reply.ToString();
        return StepProposal.StartsLikeJson(text) ? "" : StepProposal.Visible(text);
    }

    // e.g. "212 tokens · 3.4 s · 62 tokens/s". Tokens include hidden reasoning, so they can exceed the visible text.
    private static string FormatStats(ReplyStats stats)
    {
        var culture = CultureInfo.InvariantCulture;
        var seconds = stats.Duration.TotalSeconds.ToString("0.0", culture) + " s";
        return stats.OutputTokens is { } tokens && stats.TokensPerSecond is { } perSecond
            ? $"{tokens.ToString(culture)} tokens · {seconds} · {perSecond.ToString("0", culture)} tokens/s"
            : seconds;
    }

    private static void ShowError(AppSettings settings, RunningApp app, ChatSession session, Exception error)
    {
        string text;
        switch (error)
        {
            case LlmUnauthorizedException:
                text = error.Message;
                SetConnection(settings, app, session, ConnectionState.Unauthorized, error.Message);
                break;

            case LlmDailyQuotaException:
                text = $"{error.Message} Switch to a local model in Settings to keep working.";
                break;

            // Ollama answers 404 when the model is not installed.
            case HttpRequestException { StatusCode: HttpStatusCode.NotFound } when settings.IsLocalModel:
                text = $"Model '{session.ModelName}' is not installed. Run: ollama pull {session.ModelName}";
                SetConnection(settings, app, session, ConnectionState.ModelMissing, text);
                break;

            // Refused or dropped connection, or no answer before the client's timeout (Ctrl+C is handled before this).
            case HttpRequestException or IOException or OperationCanceledException when settings.IsLocalModel:
                text = "Could not reach Ollama. Start it and send your message again.";
                SetConnection(settings, app, session, ConnectionState.Unreachable, "Ollama is not running. Start it, then try again.");
                break;

            case HttpRequestException or IOException or OperationCanceledException:
                text = $"Could not reach {session.ProviderLabel}. Check your internet connection and send your message again.";
                SetConnection(settings, app, session, ConnectionState.Unreachable, $"Could not reach {session.ProviderLabel}.");
                break;

            default:
                text = error.Message;
                break;
        }

        ShowErrorPanel(text);
    }

    private static void ShowErrorPanel(string text) =>
        AnsiConsole.Write(new Panel(new Text(text, new Style(Color.Red)))
            .Header("[red]Error[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Red)
            .Padding(1, 0));

    // Stores the new state; when it changed, prints the session panel again so the status there is current.
    private static void SetConnection(AppSettings settings, RunningApp app, ChatSession session, ConnectionState state, string detail)
    {
        if (settings.ConnectionState == state && settings.ConnectionDetail == detail)
        {
            return;
        }

        settings.ConnectionState = state;
        settings.ConnectionDetail = detail;
        AnsiConsole.WriteLine();
        AnsiConsole.Write(SessionPanel(settings, app, session));
    }

    // Model text is shown as a Text widget, never as markup, so "[" and "]" in a reply can't break rendering.
    private static Panel ReplyPanel(string? text, string provider = "", TimeSpan waited = default)
    {
        IRenderable body = text is null
            ? new Markup(Thinking(provider, waited))
            : new Text(text, new Style(Neon));

        return new Panel(body)
            .Header($"[{Neon.ToMarkup()}]VERA[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Neon)
            .Padding(1, 0);
    }

    private static string Thinking(string provider, TimeSpan waited)
    {
        var seconds = ((int)waited.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        return waited < WaitingTick ? "[grey]thinking…[/]"
            : waited < SlowAfter ? $"[grey]thinking… {seconds} s[/]"
            : $"[grey]thinking… {seconds} s[/]\n[yellow]{Markup.Escape(provider)} is slow or busy. VERA tries again by itself for a while. Press Ctrl+C to stop waiting.[/]";
    }

    private static Panel SessionPanel(AppSettings settings, RunningApp app, ChatSession session)
    {
        var connectedTo = settings.ConnectionState switch
        {
            ConnectionState.Connected => $"[teal]{Markup.Escape(session.ProviderLabel)}[/] [green]✓[/]",
            ConnectionState.ModelMissing or ConnectionState.Unauthorized => $"[yellow]{Markup.Escape(settings.ConnectionDetail)}[/]",
            _ => $"[red]{Markup.Escape(settings.ConnectionDetail)}[/]",
        };

        // The title from the last read, e.g. the browser's new tab after /refresh; the picker's title is from before the chat.
        var current = session.App is { WindowTitle.Length: > 0 } read ? app with { WindowTitle = read.WindowTitle } : app;

        var grid = new Grid()
            .AddColumn(new GridColumn().NoWrap())
            .AddColumn()
            .AddRow("[grey]Mode[/]", _mode == InteractionMode.Vision ? "[teal]Pure CV[/]" : "[teal]Classic[/]")
            .AddRow("[grey]Process[/]", $"[teal]{Markup.Escape(current.ToString())}[/]")
            .AddRow("[grey]Model[/]", $"[teal]{Markup.Escape(session.ModelName)}[/]")
            .AddRow("[grey]Connected to[/]", connectedTo)
            .AddRow("[grey]Window[/]", WindowSummary(session.App));

        // The model runs elsewhere, e.g. Gemini: say what is hidden from it and what isn't (#30, #31).
        if (session.HidesPersonalData)
        {
            grid.AddRow(
                "[grey]Privacy[/]",
                $"[grey]In text, always hidden from {Markup.Escape(session.ProviderLabel)}:[/] [teal]emails, phone and card numbers, codes, login fields and your hide list[/]\n"
                + $"[grey]On pictures, covered:[/] {PrivacyQuestion.Covered(settings)} [grey]({PrivacyQuestion.Command} changes it)[/]");
        }

        return new Panel(grid)
            .Header("[bold]Session[/]")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Teal)
            .Expand();
    }

    // Reads the app's window and tells the model about it. A window that can't be read is shown in the Session panel, not as an error.
    // Saves what the model would get, without asking it (#104). The tester looks at it in Vera.Vision.Lab.
    private static async Task PreviewAsync(AppSettings settings, RunningApp app, ChatSession session, VisionPreviewService preview)
    {
        PreviewResult result;
        try
        {
            result = await AnsiConsole.Status()
                .StartAsync("Reading the app's window…", _ => preview.PreviewAsync(app.Id, app.WindowTitle, app.Window, CancellationToken.None));
        }
#pragma warning disable CA1031 // In Pure Computer Vision the read asks the model, which can fail in many ways; the chat must stay open.
        catch (Exception e)
#pragma warning restore CA1031
        {
            ShowError(settings, app, session, e);
            return;
        }

        AnsiConsole.MarkupLine(result.FrameFolder is { } folder
            ? $"[grey]Preview saved:[/] {Markup.Escape(folder)} [grey]Open it in Vera.Vision.Lab ([teal]dotnet run --project tools/Vera.Vision.Lab[/]).[/]"
            : $"[yellow]{Markup.Escape(result.Problem ?? "Nothing was saved.")}[/]");
    }

    // True when the window was read. Otherwise the error is shown and the model keeps what it was told before.
    // `again` never reuses an earlier reading of the window (/refresh after a poor detection).
    // `all` asks the model for every element even when the window is read with OCR (/elements in Pure Computer Vision).
    private static async Task<bool> ReadAppAsync(
        AppSettings settings, RunningApp app, ChatSession session, ChatAppContextReader appReader, bool again = false, bool all = false, CancellationToken ct = default)
    {
        var error = await TryReadAppAsync(app, session, appReader, again, all, ct);
        Ui.ShowNotices(settings);
        if (error is null)
        {
            return !ct.IsCancellationRequested;
        }

        ShowError(settings, app, session, error);
        return false;
    }

    // Null when the window was read or `ct` stopped it; otherwise why not, e.g. the model's quota ran out or there is no internet (Pure Computer Vision asks the model).
    private static async Task<Exception?> TryReadAppAsync(
        RunningApp app, ChatSession session, ChatAppContextReader appReader, bool again = false, bool all = false, CancellationToken ct = default)
    {
        try
        {
            var context = await AnsiConsole.Status()
                .StartAsync(all ? "Reading everything in the app's window…" : "Reading the app's window…", _ => (again, all) switch
                {
                    (_, true) => appReader.ReadAllAsync(app.Id, app.Name, app.WindowTitle, ct, app.Window),
                    (true, _) => appReader.ReadAgainAsync(app.Id, app.Name, app.WindowTitle, ct, app.Window),
                    _ => appReader.ReadAsync(app.Id, app.Name, app.WindowTitle, ct, app.Window),
                });
            session.SetApp(context);
            return null;
        }
        // Whatever fails while Esc stops the read is part of stopping, not an error to show.
        catch (Exception) when (ct.IsCancellationRequested)
        {
            return null;
        }
#pragma warning disable CA1031 // In Pure Computer Vision the read asks the model, which can fail in many ways; the chat must stay open.
        catch (Exception e)
#pragma warning restore CA1031
        {
            return e;
        }
    }

    // e.g. "23 elements seen", or why the window couldn't be read.
    private static string WindowSummary(ChatAppContext? app) => app switch
    {
        null => "[grey]not read[/]",
        { Problem: { } problem } => $"[yellow]{Markup.Escape(problem)}[/]",
        { ElementCount: 0 } => $"[yellow]No buttons or fields found. Type {RefreshCommand} to read it again.[/]",
        { ScreenTextKeptBack: true } => $"[teal]{app.ElementCount.ToString(CultureInfo.InvariantCulture)} elements seen[/][grey], text not sent: this window involves a password[/]",
        { TextLineCount: 0 } => $"[teal]{app.ElementCount.ToString(CultureInfo.InvariantCulture)} elements seen[/]",
        _ => $"[teal]{app.ElementCount.ToString(CultureInfo.InvariantCulture)} elements and {app.TextLineCount.ToString(CultureInfo.InvariantCulture)} lines of text seen[/]",
    };

    // Every element VERA read, so the tester can check what the model can know about. The model gets at most `limit` of them.
    private static void ShowElements(ChatAppContext? app, int limit)
    {
        if (app is null || app.ElementCount == 0)
        {
            AnsiConsole.MarkupLine($"[yellow]VERA has read no elements in this window.[/] [grey]Type {RefreshCommand} to read it again.[/]");
            return;
        }

        var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey)
            .AddColumn("[grey]#[/]").AddColumn("[grey]Role[/]").AddColumn("[grey]Name[/]");
        foreach (var e in app.Elements.Where(e => e.Id > 0 && !TextLines.Is(e)))
        {
            table.AddRow(
                e.Id.ToString(CultureInfo.InvariantCulture),
                Markup.Escape(e.Role),
                e.Name.Length == 0 ? "[grey](no name, not sent)[/]" : Markup.Escape(e.Name) + (e.IsEnabled ? "" : " [grey](disabled)[/]"));
        }

        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine(
            $"[grey]{app.ElementCount.ToString(CultureInfo.InvariantCulture)} elements. The model gets the named ones, up to {limit.ToString(CultureInfo.InvariantCulture)}.[/]");
    }

    // The text VERA read in the window, top to bottom, as the model gets it (after the privacy rules). Nothing is sent.
    private static void ShowText(ChatAppContext? app, bool hidesPersonalData)
    {
        if (app is { ScreenTextKeptBack: true })
        {
            AnsiConsole.MarkupLine("[yellow]VERA read text in this window but keeps it from the model, because the window involves a password.[/] [grey]Checks with text in quotes, like expect \"Wrong password\", still work: they run on this computer.[/]");
            return;
        }

        if (app is null || app.TextLineCount == 0)
        {
            AnsiConsole.MarkupLine($"[yellow]VERA has read no text in this window.[/] [grey]This computer may not read text in screenshots. Type {RefreshCommand} to read it again.[/]");
            return;
        }

        var table = new Table().Border(TableBorder.Rounded).BorderColor(Color.Grey).AddColumn("[grey]Text[/]");
        foreach (var line in app.Elements.Where(TextLines.Is))
        {
            table.AddRow(Markup.Escape(line.Name));
        }

        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine(
            $"[grey]{app.TextLineCount.ToString(CultureInfo.InvariantCulture)} lines. The model gets up to {ChatSession.MaxTextLines.ToString(CultureInfo.InvariantCulture)}{(hidesPersonalData ? ", with emails, phone numbers and codes hidden" : "")}.[/]");
    }

    // Returns the trimmed message, or null when the tester just pressed Enter.
    private static string? Ask()
    {
        var message = AnsiConsole.Prompt(new TextPrompt<string>("[bold teal]You >[/]").AllowEmpty());
        return string.IsNullOrWhiteSpace(message) ? null : message.Trim();
    }

    private static bool Is(string message, string command) =>
        message.Equals(command, StringComparison.OrdinalIgnoreCase);
}