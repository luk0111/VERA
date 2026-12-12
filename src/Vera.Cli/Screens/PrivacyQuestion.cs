using Spectre.Console;

using Vera.Application;
using Vera.Llm;

namespace Vera.Cli.Screens;

/// <summary>Asks the tester whether to cover the private things VERA found before a model elsewhere sees the window (#31).</summary>
internal static class PrivacyQuestion
{
    private enum Pick
    {
        Cover,
        Send,
        Choose,
    }

    // The chat that runs steps now: its answers and its model. Set when a chat opens, so a steps run started from it can ask.
    private static (PrivacyAnswers Answers, ChatSession Session)? _chat;

    /// <summary>The chat opened: steps runs from it ask with these answers.</summary>
    public static void UseIn(PrivacyAnswers answers, ChatSession session) => _chat = (answers, session);

    /// <summary>
    /// After the chat read the window: gives it its app's or site's answer, without asking (the tester is asked after a step of a run).
    /// Also a window that couldn't be read: its title still goes to the model, under its own answer, not the last window's.
    /// </summary>
    public static void AfterRead(PrivacyAnswers answers, ChatSession session)
    {
        if (session.HidesPersonalData && session.App is { } app)
        {
            answers.Apply(app);
        }
    }

    /// <summary>
    /// For a steps run with a model elsewhere: after a step whose screen shows private things, asks when nobody answered for its app or site yet.
    /// <paramref name="beforeAsking"/> clears the run's status line first. Null when there is nothing to ask.
    /// </summary>
    public static Func<string, IReadOnlySet<PrivateKind>, Task>? ForRun(RunningApp app, Action beforeAsking)
    {
        if (_chat is not { } chat || !chat.Session.HidesPersonalData)
        {
            return null;
        }

        return (title, found) =>
        {
            var window = new ChatAppContext(app.Id, app.Name, title, [], Found: found);
            if (chat.Answers.Apply(window))
            {
                beforeAsking();
                Ask(chat.Answers, chat.Session, window);
            }

            return Task.CompletedTask;
        };
    }

    /// <summary>/privacy: says what was chosen for this window and asks again.</summary>
    public static void AskAgain(PrivacyAnswers answers, ChatSession session)
    {
        if (!session.HidesPersonalData)
        {
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(session.ProviderLabel)} runs on this computer, so nothing is covered or hidden from it.[/]");
            return;
        }

        if (session.App is not { Problem: null } app || app.PrivateFound.Count == 0)
        {
            AnsiConsole.MarkupLine("[grey]VERA found nothing private in this window. Password fields are always covered.[/]");
            return;
        }

        AnsiConsole.MarkupLine($"[grey]{Markup.Escape(Summary(answers, session) ?? "")}[/]");
        Ask(answers, session, app);
    }

    /// <summary>What the Session panel says about privacy for the window; null for a model on this computer.</summary>
    public static string? Summary(PrivacyAnswers? answers, ChatSession session)
    {
        if (!session.HidesPersonalData)
        {
            return null;
        }

        const string Passwords = " Password fields are always covered.";
        if (session.App is not { Problem: null } app)
        {
            return "Private things are covered with black boxes and hidden in the text." + Passwords;
        }

        var send = answers?.For(app);
        var sent = send is null ? [] : app.PrivateFound.Where(send.Contains).ToList();
        if (sent.Count == 0)
        {
            return (app.PrivateFound.Count == 0 ? "Nothing private found in this window." : $"Covered with black boxes and hidden in the text: {PrivacyAnswers.Describe(app.PrivateFound)}.")
                + Passwords;
        }

        var covered = app.PrivateFound.Except(sent).ToList();
        return $"You chose to send as they are: {PrivacyAnswers.Describe(sent)}."
            + (covered.Count > 0 ? $" Covered: {PrivacyAnswers.Describe(covered)}." : "")
            + Passwords;
    }

    private static void Ask(PrivacyAnswers answers, ChatSession session, ChatAppContext app)
    {
        var found = app.PrivateFound;
        var provider = Markup.Escape(session.ProviderLabel);
        AnsiConsole.MarkupLine($"[yellow]VERA sees private things in this window[/] [grey]({Markup.Escape(app.WindowTitle)})[/][yellow]:[/] {Markup.Escape(PrivacyAnswers.Describe(found))}.");
        var pick = AnsiConsole.Prompt(
            new SelectionPrompt<Pick>()
                .Title($"Cover them before {provider} sees the page?")
                .HighlightStyle(new Style(Color.Teal))
                .AddChoices(Pick.Cover, Pick.Send, Pick.Choose)
                .UseConverter(p => p switch
                {
                    Pick.Cover => "Yes, cover them",
                    Pick.Send => "No, send them as they are",
                    _ => "Choose which ones",
                }));

        HashSet<PrivateKind> send = pick switch
        {
            Pick.Cover => new HashSet<PrivateKind>(),

            // Also kinds that show up later on this app or site.
            Pick.Send => Enum.GetValues<PrivateKind>().ToHashSet(),
            _ => Chosen(found),
        };

        answers.Answer(app, send);
        AnsiConsole.MarkupLine(send.Count == 0
            ? "[grey]Covered. Type [teal]/privacy[/] to change it.[/]"
            : $"[grey]{provider} gets {Markup.Escape(PrivacyAnswers.Describe(found.Where(send.Contains)))} as they are; password fields stay covered. Type [teal]/privacy[/] to change it.[/]");
    }

    // All ticked to cover; the tester unticks what to send.
    private static HashSet<PrivateKind> Chosen(IReadOnlySet<PrivateKind> found)
    {
        var prompt = new MultiSelectionPrompt<PrivateKind>()
            .Title("Which ones should be covered? [grey](space to tick or untick, enter to accept)[/]")
            .NotRequired()
            .HighlightStyle(new Style(Color.Teal))
            .UseConverter(PrivacyAnswers.Name);
        foreach (var kind in found.Order())
        {
            prompt.AddChoice(kind);
            prompt.Select(kind);
        }

        var covered = AnsiConsole.Prompt(prompt);
        return [.. found.Except(covered)];
    }
}
