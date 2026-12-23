using Vera.Application;
using Vera.Desktop.Services;

namespace Vera.Desktop.ViewModels;

/// <summary>Opens what is in the saved tests: a test, or the draft of one.</summary>
internal static class SavedOpener
{
    /// <summary>Opens a saved test or a draft where it was left; or says why that can't be done. Asks first when another test is being made.</summary>
    public static async Task<string?> OpenAsync(AppViewModel app, SavedTest test)
    {
        var name = Words.AppName(test.App);
        if (app.Vera.Apps().FirstOrDefault(a => a.Name == test.App) is not { } running)
        {
            return $"{name} isn't open. Open {name} first, then try again.";
        }

        await app.LeaveTestAsync(async () =>
        {
            var session = await app.Vera.OpenAsync(running);
            var talk = new Conversation(test.Talk);
            var steps = test.Steps.Count > 0 ? new StepsViewModel(app, session, test) : null;
            if (steps is not null && !test.LookAgain && test.Asked.Count == 0)
            {
                app.GoOn(test, talk, steps);
                return;
            }

            var answer = steps is not null && test.LookAgain ? "VERA has to write these steps again: it only knows how they go on while the test is open." : null;
            var write = new WriteTestViewModel(app, session, test.What, answer, talk, steps, test.Asked);
            await write.LoadAsync();
            if (steps is null || test.LookAgain)
            {
                app.GoOn(test, talk, write);
                return;
            }

            // The answer to VERA that is half written waits behind the steps.
            steps.ComeFrom(write, steps.Name);
            app.GoOn(test, talk, steps);
        });
        return null;
    }
}
