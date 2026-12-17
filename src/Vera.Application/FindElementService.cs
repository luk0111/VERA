using Vera.Core;
using Vera.Llm;
using Vera.Reporting;

namespace Vera.Application;

/// <summary>
/// Finds one element in a running app: reads its window, asks the model which element it is, and saves a screenshot with it boxed.
/// It is the agent loop's look-and-decide step, run once and shown to the tester. <see cref="ClickAsync"/> and <see cref="TypeAsync"/> then act on what was found, if the tester asks.
/// VERA's window gets the front back after each reading and action (#58).
/// </summary>
/// <param name="front">Brings VERA's window back after the app was brought to the front; null leaves the app in front.</param>
/// <param name="trail">Keeps the secrets a steps run typed out of every reading; a new, empty one when null.</param>
/// <param name="textReader">Reads the text in the screenshot, so plain text can be found too (#60); null finds only elements.</param>
/// <param name="hideWords">For a model that doesn't run on this computer: the saved picture is covered like the model's (#31), so the tester sees what it saw. Null covers nothing.</param>
/// <param name="mode">How the app is read: its list of elements, or the picture of the screen.</param>
/// <param name="privacy">What the tester ticked to cover for this app (#31).</param>
/// <param name="pictures">Finds faces, documents and codes to cover on the picture, on this computer.</param>
public sealed class FindElementService(
    Func<AppTarget, IAppAdapter> newAdapter, ILlmClient llm, string outputDirectory, IFrontWindow? front = null, SecretTrail? trail = null, ITextReader? textReader = null,
    IReadOnlyCollection<string>? hideWords = null, InteractionMode mode = InteractionMode.UiTree, PrivacyChoice? privacy = null,
    IPictureFinder? pictures = null)
{
    /// <param name="what">What the tester typed, e.g. <c>Log in button</c>.</param>
    /// <exception cref="InvalidOperationException">The app is closed or has no window.</exception>
    /// <param name="window">The picked window (<see cref="RunningAppInfo.Window"/>); 0 finds it by <paramref name="windowTitle"/>.</param>
    public async Task<FindResult> FindAsync(int processId, string windowTitle, string what, CancellationToken ct, nint window = 0)
    {
        var target = Target(processId, windowTitle, window);

        // Back to VERA right after the reading: asking the model can take a while, and the tester watches VERA meanwhile.
        var screen = await FocusReturn.AroundAsync(front, async () =>
        {
            var adapter = newAdapter(target);
            await using (adapter.ConfigureAwait(false))
            {
                await adapter.StartAsync(target, ct).ConfigureAwait(false);
                return Trail.Hide(processId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));
            }
        }).ConfigureAwait(false);

        // Read after the secrets are painted over, so they can't be read back.
        screen = await ScreenTextReading.AddAsync(textReader, screen, ct).ConfigureAwait(false);

        UiElement? element;
        string reason;
        try
        {
            (element, reason) = await ElementFinder.FindAsync(llm, screen, target, what, ct).ConfigureAwait(false);
        }
        catch (ModelGaveUpException e)
        {
            // In Find it is the same as not finding it; the message says why.
            (element, reason) = (null, e.Message);
        }

        // The model covers its own copy; this one is for the tester.
        var shown = hideWords is null ? screen.ScreenshotPng : (await ScreenPrivacy.CoverAsync(screen, privacy?.Kinds ?? CoverKinds.Default, new CoverTools(hideWords, textReader, pictures), ct).ConfigureAwait(false)).ScreenshotPng;
        var image = element is null ? shown : ElementHighlight.DrawBox(shown, screen.Elements[0].Bounds, element.Bounds);
        var sameNameElsewhere = element is not null && screen.Elements.Count(e => e.Id >= 1 && e.Role == element.Role && e.Name == element.Name) > 1;
        return new FindResult(element is not null, element, reason, await SaveAsync(image, ct).ConfigureAwait(false), sameNameElsewhere);
    }

    /// <summary>
    /// Clicks an element that <see cref="FindAsync"/> returned. Ids and positions are only valid for one reading, so it reads the window again
    /// and clicks the same element there: same role, name and locator, the nearest to where it was if several match. No model is asked.
    /// </summary>
    /// <returns>The element as it was clicked, with its id and position in the new reading.</returns>
    /// <exception cref="InvalidOperationException">The app is closed, the element is no longer on the screen, or it can't be clicked (the message says why).</exception>
    /// <inheritdoc cref="FindAsync" path="/param[@name='window']"/>
    public Task<UiElement> ClickAsync(int processId, string windowTitle, UiElement found, CancellationToken ct, nint window = 0) =>
        ActOnAsync(Target(processId, windowTitle, window), found, (adapter, id) => adapter.ClickAsync(ActionTarget.Element(id), ClickKind.Left, ct), ct);

    /// <summary>
    /// Replaces the text of a field that <see cref="FindAsync"/> returned, finding it again as <see cref="ClickAsync"/> does.
    /// The adapter clicks the field, selects all, then types; empty text clears it.
    /// </summary>
    /// <inheritdoc cref="ClickAsync" path="/returns"/>
    /// <inheritdoc cref="ClickAsync" path="/exception"/>
    /// <inheritdoc cref="FindAsync" path="/param[@name='window']"/>
    public Task<UiElement> TypeAsync(int processId, string windowTitle, UiElement found, string text, CancellationToken ct, nint window = 0)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ActOnAsync(Target(processId, windowTitle, window), found, async (adapter, id) =>
        {
            await adapter.TypeAsync(ActionTarget.Element(id), text, ct).ConfigureAwait(false);

            // The tester's own text, never a secret (Find doesn't fill them in): the field can be read again.
            Trail.Forget(processId, found);
        }, ct);
    }

    /// <summary>
    /// Whether the element can be typed into: a text field, a text area (e.g. Windows 11 Notepad's page) or a combo box, which can often be typed into.
    /// Others (buttons, tabs, links, menus…) can only be clicked.
    /// </summary>
    public static bool AcceptsText(UiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Role is "Edit" or "Document" or "ComboBox";
    }

    /// <summary>Whether clicking the element may change or send something, from words in its name; a steps run asks before such a click too.</summary>
    /// <param name="rules">The words that count; <see cref="RiskRules.Default"/> when null.</param>
    public static bool IsRisky(UiElement element, RiskRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (rules ?? RiskRules.Default).IsRisky(element.Name);
    }

    private Task<UiElement> ActOnAsync(AppTarget target, UiElement found, Func<IAppAdapter, int, Task> act, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (TextLines.Is(found))
        {
            throw new InvalidOperationException(ScreenTextReading.CantActOn(found));
        }

        return FocusReturn.AroundAsync(front, () => ActOnSameAsync(target, found, act, ct));
    }

    private async Task<UiElement> ActOnSameAsync(AppTarget target, UiElement found, Func<IAppAdapter, int, Task> act, CancellationToken ct)
    {
        var adapter = newAdapter(target);
        await using (adapter.ConfigureAwait(false))
        {
            await adapter.StartAsync(target, ct).ConfigureAwait(false);
            var screen = Trail.Hide(target.ProcessId ?? 0, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));
            var same = ElementFinder.Same(screen.Elements, found)
                ?? throw new InvalidOperationException($"\"{found.Name}\" is no longer on the screen.");
            await act(adapter, same.Id).ConfigureAwait(false);
            return same;
        }
    }

    private SecretTrail Trail { get; } = trail ?? new SecretTrail();

    private AppTarget Target(int processId, string windowTitle, nint window) =>
        new(windowTitle, AppPlatform.Desktop, "", ProcessId: processId, Window: window, Mode: mode);

    private async Task<string> SaveAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        // Its own file, even for a second Find in the same second (#128).
        var path = OutputNames.NewFindFile(outputDirectory, DateTime.Now);
        await File.WriteAllBytesAsync(path, png, ct).ConfigureAwait(false);
        return path;
    }
}
