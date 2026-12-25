using Vera.Core;
using Vera.Knowledge;
using Vera.Llm;
using Vera.Reporting;
using Vera.Vision.Detection;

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
/// <param name="knowledge">What VERA knows about kinds of objects, so an editor's page the model calls a button can be typed into; null takes the model's word.</param>
/// <param name="rules">What counts as risky: a box found again on the same place but now read as something risky under another name isn't acted on; <see cref="RiskRules.Default"/> when null.</param>
public sealed class FindElementService(
    Func<AppTarget, IAppAdapter> newAdapter, ILlmClient llm, string outputDirectory, IFrontWindow? front = null, SecretTrail? trail = null, ITextReader? textReader = null,
    IReadOnlyCollection<string>? hideWords = null, InteractionMode mode = InteractionMode.UiTree, PrivacyChoice? privacy = null,
    IPictureFinder? pictures = null, UiKnowledge? knowledge = null, RiskRules? rules = null)
{
    /// <param name="what">What the tester typed, e.g. <c>Log in button</c>.</param>
    /// <exception cref="InvalidOperationException">The app is closed or has no window.</exception>
    /// <param name="window">The picked window (<see cref="RunningAppInfo.Window"/>); 0 finds it by <paramref name="windowTitle"/>.</param>
    public async Task<FindResult> FindAsync(int processId, string windowTitle, string what, CancellationToken ct, nint window = 0)
    {
        var target = Target(processId, windowTitle, window);

        // Back to VERA right after the reading: asking the model can take a while, and the tester watches VERA meanwhile.
        // Read with OCR, the adapter is kept until the element is found: a box the model draws lives in its reading.
        ILocatingAdapter? locating = null;
        ScreenState screen;
        UiElement? element;
        string reason;
        try
        {
            screen = await FocusReturn.AroundAsync(front, async () =>
            {
                var adapter = newAdapter(target);
                try
                {
                    await adapter.StartAsync(target, ct).ConfigureAwait(false);
                    var read = Trail.Hide(processId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));
                    locating = adapter is ILocatingAdapter { CanLocate: true } kept ? kept : null;
                    return read;
                }
                finally
                {
                    if (locating is null)
                    {
                        await adapter.DisposeAsync().ConfigureAwait(false);
                    }
                }
            }).ConfigureAwait(false);

            // Read after the secrets are painted over, so they can't be read back. Read with OCR, the lines are the elements already.
            screen = await ScreenTextReading.AddAsync(textReader, screen, ct, listLines: locating is null).ConfigureAwait(false);
            (screen, element, reason) = locating is null
                ? await AskAsync(screen, target, what, ct).ConfigureAwait(false)
                : await LocateAsync(locating, processId, screen, what, ct).ConfigureAwait(false);
        }
        finally
        {
            if (locating is not null)
            {
                await locating.DisposeAsync().ConfigureAwait(false);
            }
        }

        // Only the kind is corrected: whether the pick is the right one is for the tester to judge.
        if (knowledge is not null && element is not null)
        {
            element = ElementCheck.Check(element, what, StepUse.Type, screen.Elements[0].Bounds, AppKind.Unknown, knowledge).Element;
            screen = screen with { Elements = [.. screen.Elements.Select(e => e.Id == element.Id ? element : e)] };
        }

        // The model covers its own copy; this one is for the tester.
        var shown = hideWords is null ? screen.ScreenshotPng : (await ScreenPrivacy.CoverAsync(screen, privacy?.Kinds ?? CoverKinds.Default, new CoverTools(hideWords, textReader, pictures), ct).ConfigureAwait(false)).ScreenshotPng;
        var image = element is null ? shown : ElementHighlight.DrawBox(shown, screen.Elements[0].Bounds, element.Bounds);
        var sameNameElsewhere = element is not null && screen.Elements.Count(e => e.Id >= 1 && e.Role == element.Role && e.Name == element.Name) > 1;
        return new FindResult(element is not null, element, reason, await SaveAsync(image, ct).ConfigureAwait(false), sameNameElsewhere);
    }

    // Lists the elements for the model and asks which one it is.
    private async Task<(ScreenState Screen, UiElement? Element, string Reason)> AskAsync(ScreenState screen, AppTarget target, string what, CancellationToken ct)
    {
        try
        {
            var (element, reason, _) = await ElementFinder.FindAsync(llm, screen, target, what, ct).ConfigureAwait(false);
            return (screen, element, reason);
        }
        catch (ModelGaveUpException e)
        {
            // In Find it is the same as not finding it; the message says why.
            return (screen, null, e.Message);
        }
    }

    // "email field", "search box": the tester means the thing to type into, not the label next to it. A check box, list box or dialog box is not one.
    private static readonly string[] FieldWords = [" field", " input", " textbox", " text box", " search box", " text area", " edit box"];

    private static bool WantsField(string what)
    {
        var text = " " + what.Trim().TrimEnd('"', '\'', '.').ToLowerInvariant();
        return FieldWords.Any(word => text.EndsWith(word, StringComparison.Ordinal));
    }

    // Asks the model where the element is; a box it drew is in the adapter's latest reading, which gets the secrets hidden again and keeps the text read.
    private async Task<(ScreenState Screen, UiElement? Element, string Reason)> LocateAsync(ILocatingAdapter locating, int processId, ScreenState screen, string what, CancellationToken ct)
    {
        UiElement? element;
        string reason;
        try
        {
            (element, reason, _) = await ElementFinder.LocateAsync(locating, what, ElementFinder.Care.Act, WantsField(what), ct).ConfigureAwait(false);
        }
        catch (ModelGaveUpException e)
        {
            return (screen, null, e.Message);
        }

        if (locating.Latest is not { } latest)
        {
            return (screen, element, reason);
        }

        var shown = Trail.Hide(processId, latest) with { Texts = screen.Texts };
        if (element is null)
        {
            return (shown, null, reason);
        }

        // Not in the reading the box is drawn on and Click acts from: not found.
        return shown.Elements.FirstOrDefault(e => e.Id == element.Id) is { } inScreen
            ? (shown, inScreen, reason)
            : (shown, null, ElementFinder.LostReason);
    }

    /// <summary>
    /// Clicks an element that <see cref="FindAsync"/> returned. Ids and positions are only valid for one reading, so it reads the window again
    /// and clicks the same element there: same role, name and locator, the nearest to where it was if several match. No model is asked,
    /// except for a box the model drew when the picture has changed since: then it is asked again where the element is.
    /// </summary>
    /// <returns>The element as it was clicked, with its id and position in the new reading.</returns>
    /// <exception cref="InvalidOperationException">The app is closed, the element is no longer on the screen, or it can't be clicked (the message says why).</exception>
    /// <inheritdoc cref="FindAsync" path="/param[@name='window']"/>
    /// <param name="what">What the tester typed to find it, which the model is asked for again; the element's name when null.</param>
    public Task<UiElement> ClickAsync(int processId, string windowTitle, UiElement found, CancellationToken ct, nint window = 0, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(found);

        // Asked again as Find asked: for a field, the model must not answer with the label next to it.
        var wantsField = WantsField(string.IsNullOrWhiteSpace(what) ? found.Name : what) || AcceptsText(found);
        return ActOnAsync(Target(processId, windowTitle, window), found, what, wantsField, (adapter, id) => adapter.ClickAsync(ActionTarget.Element(id), ClickKind.Left, ct), ct);
    }

    /// <summary>
    /// Replaces the text of a field that <see cref="FindAsync"/> returned, finding it again as <see cref="ClickAsync"/> does.
    /// The adapter clicks the field, selects all, then types; empty text clears it.
    /// </summary>
    /// <inheritdoc cref="ClickAsync" path="/returns"/>
    /// <inheritdoc cref="ClickAsync" path="/exception"/>
    /// <inheritdoc cref="FindAsync" path="/param[@name='window']"/>
    /// <inheritdoc cref="ClickAsync" path="/param[@name='what']"/>
    public Task<UiElement> TypeAsync(int processId, string windowTitle, UiElement found, string text, CancellationToken ct, nint window = 0, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ActOnAsync(Target(processId, windowTitle, window), found, what, wantsField: true, async (adapter, id) =>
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

    private Task<UiElement> ActOnAsync(AppTarget target, UiElement found, string? what, bool wantsField, Func<IAppAdapter, int, Task> act, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(found);
        if (TextLines.Is(found))
        {
            throw new InvalidOperationException(ScreenTextReading.CantActOn(found));
        }

        return FocusReturn.AroundAsync(front, () => ActOnSameAsync(target, found, what, wantsField, act, ct));
    }

    private async Task<UiElement> ActOnSameAsync(AppTarget target, UiElement found, string? what, bool wantsField, Func<IAppAdapter, int, Task> act, CancellationToken ct)
    {
        var adapter = newAdapter(target);
        await using (adapter.ConfigureAwait(false))
        {
            await adapter.StartAsync(target, ct).ConfigureAwait(false);
            var processId = target.ProcessId ?? 0;
            var screen = Trail.Hide(processId, await adapter.GetScreenStateAsync(ct).ConfigureAwait(false));

            // A box the model drew isn't in a reading of a changed picture: the model is asked again where it is, by what the tester typed,
            // else by the name it gave the box. A box without either is gone: the model can't be asked for nothing.
            var description = !string.IsNullOrWhiteSpace(what) ? what : found.Name;
            UiElement? same;
            try
            {
                (same, _) = await ElementFinder.FollowAsync(
                    adapter, screen, found, description, ElementFinder.Care.Act, wantsField, read => Trail.Hide(processId, read), ct).ConfigureAwait(false);
            }
            catch (ModelGaveUpException e)
            {
                throw new InvalidOperationException(e.Message, e);
            }

            if (same is null)
            {
                throw new InvalidOperationException(description.Length > 0 ? $"\"{description}\" is no longer on the screen." : "The element is no longer on the screen.");
            }

            // Asked again on a changed picture, the model may point at something else: only what the tester chose to act on is.
            // Asked for a field to type into, the same thing may come back as a field. A box drawn on the same place is the same thing, whatever the model calls it now.
            if (!ElementFinder.SameThing(found, same) && !(wantsField && AcceptsText(same) && ElementFinder.SameName(same, found)))
            {
                throw new InvalidOperationException($"What VERA found changed since (now {ElementFinder.Describe(same)}), so it did nothing. Find it again.");
            }

            // OCR reads a menu bar as one line: the words the tester typed are acted on, not the line's middle.
            // Matched by place only, the narrowed words must still be where the tester approved: the click is not moved outside the box.
            var byPlace = ElementFinder.SameByPlaceOnly(found, same);
            if (adapter is ILocatingAdapter { CanLocate: true } locating && locating.Narrow(same, description) is { } part)
            {
                if (byPlace && !ElementFinder.ClickInside(found, part))
                {
                    throw new InvalidOperationException($"{ElementFinder.Describe(found)} is no longer where it was, so it did nothing. Find it again.");
                }

                same = part;
            }

            // Matched by place only and read now as something else that is risky ("Send" chosen, "Delete account" now): that was never chosen.
            if (byPlace && ElementFinder.RenamedToRisky(found, same, Rules))
            {
                throw new InvalidOperationException($"{ElementFinder.Renamed(found, same)} Find it again.");
            }

            await act(adapter, same.Id).ConfigureAwait(false);
            return same;
        }
    }

    private SecretTrail Trail { get; } = trail ?? new SecretTrail();

    private RiskRules Rules => rules ?? RiskRules.Default;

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
