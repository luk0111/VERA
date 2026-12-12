using System.Globalization;

using Spectre.Console;
using Vera.Application;
using Vera.Core;

namespace Vera.Cli.Screens;

/// <summary>
/// Plays a saved run of the app again without the AI (#36): each action goes to the element the first run used.
/// VERA can't restart apps, so the tester puts the app back where the run started before each replay.
/// </summary>
internal static class ReplayScreen
{
    private enum After
    {
        Again,
        Back,
    }

    /// <summary>Lets the tester pick one of the app's saved runs and replay it, as often as they like.</summary>
    /// <param name="ran">Told about every replay, with the steps it played.</param>
    public static async Task ShowAsync(AppSettings settings, RunningApp app, StepRunner runner, Action<IReadOnlyList<StepCommand>, StepRunResult> ran)
    {
        var runs = ReplaySource.List(runner.OutputDirectory, app.Name);
        if (runs.Count == 0)
        {
            AnsiConsole.MarkupLine($"[grey]No saved runs of {Markup.Escape(app.Name)} to replay yet. Run some steps first.[/]");
            AnsiConsole.WriteLine();
            return;
        }

        // -1 is Back: a prompt can't offer null.
        var picked = AnsiConsole.Prompt(
            new SelectionPrompt<int>()
                .Title("Which run do you want to replay?")
                .HighlightStyle(Ui.Highlight)
                .PageSize(12)
                .AddChoices([.. Enumerable.Range(0, runs.Count), -1])
                .UseConverter(i => i < 0 ? "Back" : Markup.Escape(Label(runs[i]))));
        if (picked < 0)
        {
            return;
        }

        do
        {
            if (await ReplayAsync(settings, app, runner, runs[picked]) is { } result)
            {
                ran(runs[picked].Steps, result);
            }
        }
        while (Next() == After.Again);
    }

    /// <summary>Asks the tester to put the app back, then replays <paramref name="run"/>.</summary>
    /// <returns>How the replay went; null when the tester went back or it couldn't start.</returns>
    public static async Task<StepRunResult?> ReplayAsync(AppSettings settings, RunningApp app, StepRunner runner, ReplaySource run)
    {
        AnsiConsole.MarkupLine($"[grey]Replaying the run of {Markup.Escape(When(run))} without the AI: each action goes to the element that run used.[/]");
        if (run.Steps.Count < run.Record.Steps.Count)
        {
            AnsiConsole.MarkupLine($"[grey]It stops after step {run.Steps.Count}, where that run ended.[/]");
        }

        var ready = AnsiConsole.Prompt(
            new SelectionPrompt<bool>()
                .Title("Put the app back where that run started, then choose Replay.")
                .HighlightStyle(Ui.Highlight)
                .AddChoices(true, false)
                .UseConverter(r => r ? "Replay" : "Back"));
        return ready
            ? await StepsScreen.RunAsync(settings, app, runner, run.Steps, proposed: run.Record.ProposedByVera, replay: run)
            : null;
    }

    private static After Next() => AnsiConsole.Prompt(
        new SelectionPrompt<After>()
            .Title("What next?")
            .HighlightStyle(Ui.Highlight)
            .AddChoices(After.Again, After.Back)
            .UseConverter(a => a == After.Again ? "Replay it again" : "Back"));

    // e.g. 12 Dec 10:15  Failed  3 steps: click the search button, ...
    private static string Label(ReplaySource run)
    {
        var first = run.Steps[0].ToString();
        var more = run.Steps.Count > 1 ? ", ..." : "";
        return $"{When(run)}  {run.Record.Verdict}  {run.Steps.Count} {(run.Steps.Count == 1 ? "step" : "steps")}: {first}{more}";
    }

    private static string When(ReplaySource run) => run.Record.Started.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
}
