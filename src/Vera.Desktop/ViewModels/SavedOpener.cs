using Vera.Application;
using Vera.Desktop.Services;

namespace Vera.Desktop.ViewModels;

/// <summary>Opens what is in the saved tests: a test, or the draft of one.</summary>
internal static class SavedOpener
{
    internal const string Gone = "That test was deleted meanwhile.";
    internal const string Unreadable = "That test can't be read right now. Try again in a moment.";

    /// <summary>What can be opened here: drafts first, then newest first. Not the draft of the test being made, nor one that another window is writing.</summary>
    public static IReadOnlyList<SavedTest> List(AppViewModel app) =>
        [.. app.Vera.Saved.List().Where(t => !t.IsDraft || (!app.Keeper.Has(t) && !app.Vera.Saved.IsTakenElsewhere(t.Id!))).OrderByDescending(t => t.IsDraft)];

    /// <summary>Opens a saved test or a draft where it was left; or says why that can't be done. Asks first when another test is being made.</summary>
    public static async Task<string?> OpenAsync(AppViewModel app, SavedTest test)
    {
        if (!app.Vera.Saved.Exists(test.Id))
        {
            return Gone;
        }

        var name = Words.AppName(test.App);
        if (app.Vera.Apps().FirstOrDefault(a => a.Name == test.App) is not { } running)
        {
            return $"{name} isn't open. Open {name} first, then try again.";
        }

        string? problem = null;
        await app.LeaveTestAsync(async () =>
        {
            // Again: the answer to the question can have saved this very test, and another window can have deleted it.
            if (app.Vera.Saved.Find(test.Id) is not { } now)
            {
                problem = app.Vera.Saved.Exists(test.Id) ? Unreadable : Gone;
                return;
            }

            test = now;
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
        return problem;
    }
}
