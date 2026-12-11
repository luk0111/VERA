using Spectre.Console;
using Vera.Core;

namespace Vera.Cli.Screens;

/// <summary>Lets the tester choose how VERA looks at the app: through Windows' buttons and fields, or only through the picture.</summary>
internal static class ModePicker
{
    private enum Choice
    {
        Classic,
        Vision,
        Back,
    }

    /// <returns>The chosen mode, or null when the tester chose Back.</returns>
    public static InteractionMode? Pick(AppSettings settings)
    {
        while (true)
        {
            Ui.ShowHeader(settings);
            Ui.Title("Start testing an app");
            var choice = AnsiConsole.Prompt(
                new SelectionPrompt<Choice>()
                    .Title("How should VERA look at the app?")
                    .HighlightStyle(Ui.Highlight)
                    .AddChoices(Enum.GetValues<Choice>())
                    .UseConverter(c => c switch
                    {
                        Choice.Classic => "Classic (buttons and fields from Windows)",
                        Choice.Vision => "Pure Computer Vision + Vision Lab (only the picture)",
                        _ => "Back",
                    }));
            if (choice == Choice.Vision && OperatingSystem.IsMacOS())
            {
                AnsiConsole.MarkupLine("[yellow]Pure Computer Vision is Windows only for now.[/]");
                AnsiConsole.WriteLine();
                continue;
            }

            return choice switch
            {
                Choice.Classic => InteractionMode.UiTree,
                Choice.Vision => InteractionMode.Vision,
                _ => null,
            };
        }
    }
}
