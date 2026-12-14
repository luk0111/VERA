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
    // Replays offered after a failed run: enough to tell flaky from reproducible without keeping the tester long.
    private const int MostOffered = 3;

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
        if (picked >= 0)
        {
            await RepeatAsync(settings, app, runner, runs[picked], ran, "Put the app back where that run started, then choose Replay.", int.MaxValue);
        }
    }

    /// <summary>After a failed run: offers to replay it without the AI, up to 3 times, to see if the failure repeats.</summary>
    public static async Task OfferAsync(AppSettings settings, RunningApp app, StepRunner runner, StepRunResult failed, Action<IReadOnlyList<StepCommand>, StepRunResult> ran)
    {
        ReplaySource run;
        try
        {
            run = ReplaySource.Load(failed.Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException)
        {
            // The run couldn't be saved: there is nothing to replay.
            return;
        }

        await RepeatAsync(settings, app, runner, run, ran, "Replay without the AI to see if the failure repeats? Put the app back where the run started first.", MostOffered);
    }

    // Each replay needs the tester to put the app back first, so VERA asks before every one; the verdict so far follows each.
    private static async Task RepeatAsync(
        AppSettings settings, RunningApp app, StepRunner runner, ReplaySource run, Action<IReadOnlyList<StepCommand>, StepRunResult> ran, string firstQuestion, int most)
    {
        List<StepRunResult> replays = [];
        while (replays.Count < most && Ready(replays.Count == 0 ? firstQuestion : "Replay it again? Put the app back where the run started first."))
        {
            AnsiConsole.MarkupLine($"[grey]Replaying the run of {Markup.Escape(When(run))} without the AI: each action goes to the element that run used.[/]");
            if (run.Steps.Count < run.Record.Steps.Count)
            {
                AnsiConsole.MarkupLine($"[grey]It stops after step {run.Steps.Count}, where that run ended.[/]");
            }

            if (await StepsScreen.RunAsync(settings, app, runner, run.Steps, proposed: run.Record.ProposedByVera, replay: run) is not { } result)
            {
                return;
            }

            ran(run.Steps, result);
            replays.Add(result);
            if (ReplayVerdict.Of(run.Record, replays) is { } verdict)
            {
                AnsiConsole.MarkupLine($"[bold]{Markup.Escape(verdict)}[/]");
                AnsiConsole.WriteLine();
            }
        }
    }

    private static bool Ready(string question) => AnsiConsole.Prompt(
        new SelectionPrompt<bool>()
            .Title(Markup.Escape(question))
            .HighlightStyle(Ui.Highlight)
            .AddChoices(true, false)
            .UseConverter(r => r ? "Replay" : "No, go on"));

    // e.g. 12 Dec 10:15  Failed  3 steps: click the search button, ...
    private static string Label(ReplaySource run)
    {
        var first = run.Steps[0].ToString();
        var more = run.Steps.Count > 1 ? ", ..." : "";
        return $"{When(run)}  {run.Record.Verdict}  {run.Steps.Count} {(run.Steps.Count == 1 ? "step" : "steps")}: {first}{more}";
    }

    private static string When(ReplaySource run) => run.Record.Started.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
}
