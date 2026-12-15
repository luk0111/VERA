using Spectre.Console;
using Vera.Application;
using Vera.Core;
using Vera.Llm;

namespace Vera.Cli.Screens;

/// <summary>What to cover on the pictures of the app tested now: where it is saved, and what applies (#31).</summary>
/// <param name="saved">The answers, per app.</param>
/// <param name="now">What everything that sends or saves a picture reads.</param>
internal sealed class PrivacySettings(PrivacyChoices saved, PrivacyChoice now)
{
    public PrivacyChoices Saved { get; } = saved;

    public PrivacyChoice Now { get; } = now;

    /// <summary>False for a model on this computer: no picture leaves it, so nothing is covered and nothing is asked.</summary>
    public bool Applies { get; set; }
}

/// <summary>Asks the tester, once per app, what VERA covers on its pictures before they go to a model elsewhere (#31). /privacy asks again.</summary>
internal static class PrivacyQuestion
{
    public const string Command = "/privacy";

    private static readonly CoverKinds[] Kinds =
        [CoverKinds.PrivateText, CoverKinds.Faces, CoverKinds.Documents, CoverKinds.Codes, CoverKinds.Numbers, CoverKinds.Typed, CoverKinds.Photos];

    /// <summary>Before the first picture of <paramref name="app"/> is taken: uses the saved answer, or asks when there is none.</summary>
    /// <param name="hosted">The model doesn't run on this computer.</param>
    public static async Task StartAsync(AppSettings settings, RunningApp app, bool hosted)
    {
        var privacy = settings.Privacy;
        privacy.Applies = hosted;
        if (!hosted)
        {
            privacy.Now.Kinds = CoverKinds.None;
            return;
        }

        // Until it is answered, e.g. when something goes wrong here.
        privacy.Now.Kinds = CoverKinds.Default;
        if (await privacy.Saved.LoadAsync(app.Name, CancellationToken.None) is { } saved)
        {
            privacy.Now.Kinds = privacy.Saved.Apply(saved);
            return;
        }

        Ui.ShowHeader(settings);
        Ui.Title("Privacy");
        await AskAsync(settings, app);
    }

    /// <summary>/privacy: shows what is covered now, and asks again.</summary>
    public static async Task ChangeAsync(AppSettings settings, RunningApp app)
    {
        if (!settings.Privacy.Applies)
        {
            AnsiConsole.MarkupLine("[grey]This model runs on your computer: no picture leaves it, so nothing is covered.[/]");
            return;
        }

        AnsiConsole.MarkupLine(Line(settings));
        await AskAsync(settings, app);
        AnsiConsole.MarkupLine(Line(settings));
    }

    /// <summary>For the Session panel and every run, e.g. "Privacy: private text, faces"; empty for a model on this computer.</summary>
    public static string Line(AppSettings settings) => settings.Privacy.Applies ? $"[grey]Privacy:[/] {Covered(settings)}" : "";

    /// <summary>What is covered, without "Privacy:". What this system can't find is left out.</summary>
    public static string Covered(AppSettings settings)
    {
        var kinds = settings.Privacy.Now.Kinds & ~MacOnly;
        var text = PrivacyChoices.Describe(kinds);
        return kinds == CoverKinds.None ? $"[red]{text}[/]"
            : kinds.HasFlag(CoverKinds.PrivateText) ? $"[teal]{text}[/]"
            : $"[teal]{text}[/] [yellow](passwords, emails and codes are not covered)[/]";
    }

    // Windows has nothing built in that finds these in a picture.
    private static CoverKinds MacOnly => OperatingSystem.IsWindows() ? CoverKinds.Documents | CoverKinds.Codes : CoverKinds.None;

    private static async Task AskAsync(AppSettings settings, RunningApp app)
    {
        var privacy = settings.Privacy;
        var (model, company) = ModelAndCompany(settings);
        AnsiConsole.MarkupLine($"VERA will send pictures of \"[teal]{Markup.Escape(app.Name)}[/]\" to {Markup.Escape(model == company ? model : $"{model} ({company})")}.");
        var prompt = new MultiSelectionPrompt<CoverKinds>()
            .Title("What should VERA cover first? (Space ticks, Enter saves)")
            .HighlightStyle(Ui.Highlight)
            .NotRequired()
            .InstructionsText("")
            .AddChoices(Kinds)
            .UseConverter(kind => Name(kind, privacy.Saved.AllowUncovered));
        foreach (var kind in Kinds.Where(k => privacy.Now.Kinds.HasFlag(k)))
        {
            prompt.Select(kind);
        }

        var ticked = AnsiConsole.Prompt(prompt).Aggregate(CoverKinds.None, (all, kind) => all | kind);
        if (!ticked.HasFlag(CoverKinds.PrivateText))
        {
            if (!privacy.Saved.AllowUncovered)
            {
                ticked |= CoverKinds.PrivateText;
                AnsiConsole.MarkupLine("[yellow]Private text is required by your company, so it stays covered.[/]");
            }
            else if (!Confirmed(app, company))
            {
                ticked |= CoverKinds.PrivateText;
                AnsiConsole.MarkupLine("[grey]Private text stays covered.[/]");
            }
        }

        privacy.Now.Kinds = ticked;
        await privacy.Saved.SaveAsync(app.Name, ticked, CancellationToken.None);
    }

    // Typed in full: Enter, pressed by habit, must never do this.
    private static bool Confirmed(RunningApp app, string company)
    {
        var answer = AnsiConsole.Prompt(
            new TextPrompt<string>($"[yellow]Passwords, emails and codes on {Markup.Escape(app.Name)} will go to {Markup.Escape(company)} uncovered.[/] Type [teal]yes[/] to confirm.")
                .AllowEmpty());
        return string.Equals(answer.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    }

    private static string Name(CoverKinds kind, bool allowUncovered)
    {
        var name = kind switch
        {
            CoverKinds.PrivateText => "Private text: passwords, emails, phone numbers, codes, card numbers, IDs" + (allowUncovered ? "" : " [grey](required by your company)[/]"),
            CoverKinds.Faces => "Faces",
            CoverKinds.Documents => "ID cards and passports with a photo",
            CoverKinds.Codes => "QR codes and barcodes",
            CoverKinds.Numbers => "Every number on the screen",
            CoverKinds.Typed => "Everything typed in fields",
            CoverKinds.Photos => "Every photo",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        return MacOnly.HasFlag(kind) ? $"{name} [grey](Mac only)[/]" : name;
    }

    private static (string Model, string Company) ModelAndCompany(AppSettings settings)
    {
        var model = settings.SelectedModel?.DisplayName ?? settings.ModelLabel;
        return (model, settings.SelectedModel?.Provider == "Gemini" ? "Google" : model);
    }
}
