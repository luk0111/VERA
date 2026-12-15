using Vera.Core;
using Vera.Llm;

namespace Vera.Application;

/// <summary>
/// Reads the picked app's window, so the chat model knows which app it is and what is in it,
/// and notices when the window's title changes, e.g. when the tester switches to another browser tab.
/// </summary>
/// <param name="front">Gives VERA's window the front back after each read (#58); null leaves the app in front.</param>
/// <param name="trail">Keeps the secrets a steps run typed out of what the model is told; a new, empty one when null.</param>
/// <param name="textReader">Reads the text in the window, e.g. prices and messages, so the chat can answer about it (#140); null reads only the elements.</param>
/// <param name="mode">How the app is read: its list of elements, or the picture of the screen.</param>
/// <param name="pictures">Finds ID cards in the window, on this computer, so their details can be kept from a model elsewhere (#31).</param>
/// <param name="forgetReadings">Drops the readings Pure Computer Vision keeps for unchanged windows; null when nothing is kept.</param>
public sealed class ChatAppContextReader(
    Func<AppTarget, IAppAdapter> newAdapter, IRunningAppSource runningApps, IFrontWindow? front = null, SecretTrail? trail = null, ITextReader? textReader = null,
    InteractionMode mode = InteractionMode.UiTree, Action? forgetReadings = null, IPictureFinder? pictures = null)
{
    private readonly SecretTrail _trail = trail ?? new SecretTrail();

    /// <summary>
    /// Attaches to the process and reads its window. Never fails because of the app:
    /// when the window is gone or minimized, the context has no elements and says why in <see cref="ChatAppContext.Problem"/>.
    /// </summary>
    /// <param name="window">The picked window (<see cref="RunningAppInfo.Window"/>); 0 finds it by <paramref name="windowTitle"/>.</param>
    public Task<ChatAppContext> ReadAsync(int processId, string name, string windowTitle, CancellationToken ct, nint window = 0) =>
        FocusReturn.AroundAsync(front, () => ReadWindowAsync(processId, name, windowTitle, window, ct));

    /// <summary>Like <see cref="ReadAsync"/>, but never reuses an earlier reading: the tester asked to read the window again, e.g. after a poor detection.</summary>
    public Task<ChatAppContext> ReadAgainAsync(int processId, string name, string windowTitle, CancellationToken ct, nint window = 0)
    {
        forgetReadings?.Invoke();
        return ReadAsync(processId, name, windowTitle, ct, window);
    }

    private async Task<ChatAppContext> ReadWindowAsync(int processId, string name, string windowTitle, nint window, CancellationToken ct)
    {
        // Taken before the read, so a change during the read is noticed on the next check.
        var listedTitle = ListedTitle(processId, window);

        // The window, or its title, tells the adapter which one it is when the app has several, like Find and the steps runner do (#44).
        var target = new AppTarget(windowTitle, AppPlatform.Desktop, "", ProcessId: processId, Window: window, Mode: mode);
        try
        {
            ScreenState screen;
            var adapter = newAdapter(target);
            await using (adapter.ConfigureAwait(false))
            {
                await adapter.StartAsync(target, ct).ConfigureAwait(false);
                screen = _trail.Hide(processId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));
            }

            // Read after the secrets are painted over, so they can't be read back.
            screen = await ScreenTextReading.AddAsync(textReader, screen, ct).ConfigureAwait(false);

            var found = screen.Texts.Count == 0 ? [] : await ScreenPrivacy.FindPicturesAsync(screen, CoverKinds.Documents, pictures, ct).ConfigureAwait(false);

            // The title read now is fresher than the one from the picker, e.g. after a file was opened.
            var title = string.IsNullOrWhiteSpace(screen.WindowTitle) ? windowTitle : screen.WindowTitle;
            return new ChatAppContext(
                processId, name, title, screen.Elements, ListedTitle: listedTitle, Window: window, ScreenTextKeptBack: ScreenTextReading.KeptBack(screen)) { Texts = screen.Texts, Pictures = found };
        }
        catch (InvalidOperationException e)
        {
            return new ChatAppContext(processId, name, windowTitle, [], e.Message, listedTitle, window);
        }
    }

    /// <summary>
    /// True when the system's app list now shows another title for the app than when <paramref name="last"/> was read.
    /// It only asks the app list, so it is quick and doesn't bring the app to the front.
    /// False when the title can't be known now: the app is gone, has no window, or macOS hides titles without the screen recording permission.
    /// </summary>
    public bool TitleChanged(ChatAppContext last)
    {
        ArgumentNullException.ThrowIfNull(last);
        var now = ListedTitle(last.ProcessId, last.Window);
        return now is not null && !string.Equals(now, last.ListedTitle, StringComparison.Ordinal);
    }

    // macOS tells the picked window apart itself; on Windows the picked row's handle does, since another window of the app has its own title.
    private string? ListedTitle(int processId, nint window)
    {
        var title = runningApps is IPickedWindows windows
            ? windows.TitleOf(processId)
            : runningApps.List().FirstOrDefault(a => a.ProcessId == processId && (window == 0 || a.Window == window))?.WindowTitle;
        return string.IsNullOrEmpty(title) ? null : title;
    }
}
