using Vera.Core;
using Vera.Llm;
using Vera.Vision.Detection;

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
/// <param name="listAll">For a process id, the model that lists every element on the window's picture, with typed secrets and private data covered,
/// for <see cref="ReadAllAsync"/> when the window is read with OCR; null lists nothing more.</param>
/// <param name="time">Times the limit on that listing; the system's clock when null.</param>
public sealed class ChatAppContextReader(
    Func<AppTarget, IAppAdapter> newAdapter, IRunningAppSource runningApps, IFrontWindow? front = null, SecretTrail? trail = null, ITextReader? textReader = null,
    InteractionMode mode = InteractionMode.UiTree, Action? forgetReadings = null, IPictureFinder? pictures = null, Func<int, IElementDetector>? listAll = null,
    TimeProvider? time = null)
{
    /// <summary>How long the model may take to list everything on the window. The same 90 s as the screen adapter's read limit (<c>ScreenAdapter.ReadLimit</c>), which Application can't reach.</summary>
    internal static readonly TimeSpan ListAllLimit = TimeSpan.FromSeconds(90);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SecretTrail _trail = trail ?? new SecretTrail();

    /// <summary>
    /// Attaches to the process and reads its window. Never fails because of the app:
    /// when the window is gone or minimized, the context has no elements and says why in <see cref="ChatAppContext.Problem"/>.
    /// </summary>
    /// <param name="window">The picked window (<see cref="RunningAppInfo.Window"/>); 0 finds it by <paramref name="windowTitle"/>.</param>
    public Task<ChatAppContext> ReadAsync(int processId, string name, string windowTitle, CancellationToken ct, nint window = 0) =>
        FocusReturn.AroundAsync(front, () => ReadWindowAsync(processId, name, windowTitle, window, all: false, ct));

    /// <summary>
    /// Like <see cref="ReadAsync"/>, for when the tester asks for everything on the screen. Read with OCR (Pure Computer Vision), the window's elements are only its
    /// lines of text, so the model lists every element on the picture, once, for this request. Otherwise the elements are all there already and the window is read as always.
    /// </summary>
    public Task<ChatAppContext> ReadAllAsync(int processId, string name, string windowTitle, CancellationToken ct, nint window = 0) =>
        FocusReturn.AroundAsync(front, () => ReadWindowAsync(processId, name, windowTitle, window, all: true, ct));

    /// <summary>
    /// True when the window of this app is read with OCR, so <see cref="ReadAllAsync"/> would ask the model for the full list.
    /// False when the model lists the elements anyway (the UI tree, or Vision:Reading ModelList): then nothing needs reading again.
    /// </summary>
    public async Task<bool> ReadsWithOcrAsync(int processId, string windowTitle, nint window = 0)
    {
        if (listAll is null)
        {
            return false;
        }

        var adapter = newAdapter(new AppTarget(windowTitle, AppPlatform.Desktop, "", ProcessId: processId, Window: window, Mode: mode));
        await using (adapter.ConfigureAwait(false))
        {
            return adapter is ILocatingAdapter { CanLocate: true };
        }
    }

    /// <summary>Like <see cref="ReadAsync"/>, but never reuses an earlier reading: the tester asked to read the window again, e.g. after a poor detection.</summary>
    public Task<ChatAppContext> ReadAgainAsync(int processId, string name, string windowTitle, CancellationToken ct, nint window = 0)
    {
        forgetReadings?.Invoke();
        return ReadAsync(processId, name, windowTitle, ct, window);
    }

    private async Task<ChatAppContext> ReadWindowAsync(int processId, string name, string windowTitle, nint window, bool all, CancellationToken ct)
    {
        // Taken before the read, so a change during the read is noticed on the next check.
        var listedTitle = ListedTitle(processId, window);

        // The window, or its title, tells the adapter which one it is when the app has several, like Find and the steps runner do (#44).
        var target = new AppTarget(windowTitle, AppPlatform.Desktop, "", ProcessId: processId, Window: window, Mode: mode);
        try
        {
            ScreenState screen;
            bool readWithOcr, listedByModel;
            var adapter = newAdapter(target);
            await using (adapter.ConfigureAwait(false))
            {
                await adapter.StartAsync(target, ct).ConfigureAwait(false);
                screen = _trail.Hide(processId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));
                readWithOcr = adapter is ILocatingAdapter { CanLocate: true };
                listedByModel = adapter is ILocatingAdapter { ListedByModel: true };
            }

            // Not when OCR couldn't run and the model listed every element already. A box the locator drew among the lines doesn't make it a model's list.
            if (all && readWithOcr && !listedByModel && listAll is not null && screen.Elements.Count > 0 && !screen.ScreenshotPng.IsEmpty)
            {
                // The model's names are hidden like every reading's: a secret the app shows outside its field isn't painted over on the picture.
                screen = _trail.Hide(processId, await ListAllAsync(listAll(processId), screen, ct).ConfigureAwait(false));
                readWithOcr = false;
            }

            // Read after the secrets are painted over, so they can't be read back. Read with OCR, the elements are the lines already: they aren't listed twice.
            screen = await ScreenTextReading.AddAsync(textReader, screen, ct, listLines: !readWithOcr).ConfigureAwait(false);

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

    // The model's elements in place of the OCR lines, numbered top to bottom like the screen adapter numbers them, and placed where the window is.
    // Element 0 (the window) stays; its corner is where the picture's pixels start.
    private async Task<ScreenState> ListAllAsync(IElementDetector model, ScreenState screen, CancellationToken ct)
    {
        // One overall limit: retries and rate-limit waits inside the model client could otherwise hold the tester for many minutes.
        using var limit = new CancellationTokenSource(ListAllLimit, _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, limit.Token);
        IReadOnlyList<DetectedElement> detected;
        try
        {
            detected = await model.DetectAsync(screen.ScreenshotPng, screen.WindowTitle, both.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException(
                $"The model took longer than {ListAllLimit.TotalSeconds:0} s to find the elements. Try again, or pick a faster model in Settings.");
        }

        var window = screen.Elements[0];
        var elements = new List<UiElement> { window };
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in detected.Where(d => d.Bounds.Width > 0 && d.Bounds.Height > 0).OrderBy(d => d.Bounds.Y).ThenBy(d => d.Bounds.X))
        {
            var locator = $"{d.Role}:{d.Name}";
            seen[locator] = seen.GetValueOrDefault(locator) + 1;
            var bounds = d.Bounds with { X = d.Bounds.X + window.Bounds.X, Y = d.Bounds.Y + window.Bounds.Y };
            elements.Add(new UiElement(
                elements.Count, d.Role, d.Name, bounds, IsEnabled: true, "vision:" + Locators.Counted(locator, seen[locator]), Source: ElementSource.Vision, Occurrence: seen[locator]));
        }

        return screen with { Elements = elements };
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
