using Spectre.Console;
using Vera.Adapters.Desktop;
using Vera.Application;
using Vera.Core;

namespace Vera.Cli.Screens;

internal static class StartTestScreen
{
    public static async Task ShowAsync(AppSettings settings, IRunningAppSource runningApps, Func<ChatSession> newChatSession, Func<InteractionMode, ChatAppContextReader> newReader,
        Func<InteractionMode, FindElementService> newFind, Func<InteractionMode, StepRunner> newSteps, Func<InteractionMode, VisionPreviewService> newPreview, StepFileStore store,
        VisionFrames frames, VisionLabLauncher lab, Func<AppTarget, CancellationToken, IAsyncEnumerable<RecordedAction>>? recordPicture)
    {
        if (ModePicker.Pick(settings) is not { } mode)
        {
            return;
        }

        if (mode == InteractionMode.Vision)
        {
            OpenLab(frames, lab);
        }

        if (ProcessPicker.Pick(settings, runningApps, "Start testing an app") is { } app)
        {
            var session = newChatSession();

            // The chat reads the app at once, and Pure CV sends a picture to do it, so this comes first.
            await PrivacyQuestion.StartAsync(settings, app, session.HidesPersonalData);
            await ChatScreen.ShowAsync(settings, app, session, newReader(mode), newFind(mode), newSteps(mode), newPreview(mode), store, mode, recordPicture);
        }
    }

    // Once per choice of Pure CV; the Lab keeps showing frames while VERA works.
    private static void OpenLab(VisionFrames frames, VisionLabLauncher lab)
    {
        var said = false;
        if (!frames.Save)
        {
            AnsiConsole.MarkupLine("[yellow]Saving frames is off, so Vision Lab will stay empty (Vision:Frames:Save).[/]");
            said = true;
        }

        var exe = Path.Combine(AppContext.BaseDirectory, "lab", OperatingSystem.IsWindows() ? "Vera.Vision.Lab.exe" : "Vera.Vision.Lab");
        if (lab.TryStart(exe, frames.Folder) is { } problem)
        {
            AnsiConsole.MarkupLine($"[grey]{Markup.Escape(problem)}[/]");
            said = true;
        }

        // The app picker clears the screen next, so the tester reads this first.
        if (said)
        {
            AnsiConsole.MarkupLine("[grey]Press any key to go on...[/]");
            Console.ReadKey(intercept: true);
        }
    }
}
