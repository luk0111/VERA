using Vera.Core;
using Vera.Knowledge;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>Whether an action had an effect: what was typed is in the field, or something on the screen changed. Whether that is what the step was for, only a check can tell.</summary>
internal static class StepEffect
{
    /// <summary>The only answer that says the step did nothing.</summary>
    public const string NothingChanged = "Nothing changed on the screen";

    /// <summary>What was typed can be read in the field, and it isn't the text.</summary>
    public const string OtherText = "The field shows something else";

    // How far outside a box its tick or frame may be drawn.
    private const int Edge = 3;

    /// <summary>The Check part of a step that acts. It never holds typed text or what a field shows.</summary>
    /// <param name="element">What the step acted on, as it was found before: typing looks at what is in it, other steps at whether it was ticked.</param>
    /// <param name="before">The last reading before the action.</param>
    /// <param name="after">A reading after it; with its text when the field is only a box on the picture.</param>
    /// <param name="isBrowser">Whether the app is a browser.</param>
    public static StepPart Of(StepCommand step, UiElement? element, ScreenState before, ScreenState after, bool isBrowser)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return step is TypeStep type ? OfTyping(type, element, before, after, isBrowser)
            : OtherPage(before, after, isBrowser, typed: false)
                ?? (LooksOther(before, after) || WasTicked(element, before, after) ? Done("The screen changed") : NotSure(NothingChanged));
    }

    /// <summary>
    /// Whether typing did nothing at all: not even the field looks other than before, by a single pixel. A field that shows the text its own way took it.
    /// </summary>
    /// <param name="field">What was typed into, as it was found before.</param>
    public static bool TypedNothing(UiElement field, ScreenState before, ScreenState after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return before.WindowTitle == after.WindowTitle && !LooksOther(before, after)
            && (before.ScreenshotPng.IsEmpty || after.ScreenshotPng.IsEmpty || InWindow(field, before) is not { } area
                || ScreenSimilarity.SameArea(before.ScreenshotPng, after.ScreenshotPng, area, before.Elements[0].Bounds.Width));
    }

    /// <summary>
    /// The Check part of going to a site: enter, after its address was typed. Failed when the browser stayed where it was, or shows an error page. When the site was
    /// open before, staying there is only not sure: the same page may have been loaded again.
    /// </summary>
    /// <param name="to">The site that was typed.</param>
    /// <param name="before">Where the browser was before the address was typed.</param>
    /// <param name="after">Where it is now, from <see cref="PlaceAfterGoing"/>.</param>
    /// <param name="moved">Whether the browser went anywhere, from <see cref="HasMoved"/>: it can end on the site it was on, as when that is where one signs in.
    /// An error page that is still the one from before is no new one, so it didn't.</param>
    /// <param name="stillOn">The page of the browser's own that was there before and still is, from <see cref="PlaceNow.SameOwnPage"/>: it has no site to compare.</param>
    public static StepPart OfGoing(TestSite to, PlaceNow before, PlaceNow after, bool moved, string? stillOn = null)
    {
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        // The page from before is on the site too, so its address and its title say nothing until something moved.
        var wasThere = to.Match(before) == SiteMatch.Yes;
        if (wasThere && !moved)
        {
            return NotSure(before.Host is { } same && same != to.Host ? $"Still on {same}" : "The page didn't change");
        }

        // A title that named the site while another one was open, as a search for it does, says nothing until it changes.
        // Nor does it when the page isn't listed yet: then it can be the address that is loading.
        var isThere = to.Match(after) == SiteMatch.Yes
            && (after.Host is not null || (!before.FromPage && (after.Title != before.Title || wasThere)));
        return isThere ? Done($"Opened {after.Host ?? to.Host}")
            : after.IsErrorPage ? (to.IsErrorTitle(after.Title) || (before.IsErrorPage && !moved) ? Failed("The page couldn't be opened") : NotSure("The browser shows a warning"))
            : after.Host is null && stillOn is not null && !moved ? Failed($"Still on {stillOn}, not on {to.Host}")
            : after.Host is null ? NotSure("VERA can't read which site is open")
            : after.Host == before.Host && !moved ? Failed($"Still on {after.Host}, not on {to.Host}")
            : NotSure($"Opened {after.Host} instead of {to.Host}");
    }

    /// <summary>
    /// Whether anything shows that the browser went somewhere after enter: another title or address of the page, something else on it, or an address bar
    /// that no longer shows the site that was typed; one that never showed it says nothing. When the site was open before, an address bar read off a picture
    /// isn't enough: one misread letter makes another site of it.
    /// </summary>
    /// <param name="before">The last reading before the address was typed.</param>
    /// <param name="typed">The last reading before enter: a list of suggestions may be open in it.</param>
    /// <param name="after">A reading after enter.</param>
    public static bool HasMoved(TestSite to, ScreenState before, ScreenState typed, ScreenState after)
    {
        ArgumentNullException.ThrowIfNull(to);
        if (!(ShowsSamePage(before, after) || ShowsSamePage(typed, after)))
        {
            return true;
        }

        var wasThere = to.Match(PlaceNow.Of(before, isBrowser: true)) == SiteMatch.Yes;
        return !(wasThere && PlaceNow.Of(after, isBrowser: true).FromPicture)
            && PlaceNow.InBar(after) != PlaceNow.InBar(typed)
            && to.Match(new PlaceNow(PlaceNow.InBar(after), "", FromPage: false)) == SiteMatch.No;
    }

    /// <summary>
    /// Where a browser is after enter. The address bar shows a typed address before its site is open, so it only counts when the page never says its own
    /// address, and once the browser has moved.
    /// </summary>
    /// <param name="before">Where it was before the address was typed.</param>
    /// <param name="after">A reading after enter.</param>
    /// <param name="moved">From <see cref="HasMoved"/>.</param>
    public static PlaceNow PlaceAfterGoing(PlaceNow before, ScreenState after, bool moved)
    {
        ArgumentNullException.ThrowIfNull(before);
        var now = PlaceNow.Of(after, isBrowser: true);
        return now.FromPage || now.Host is null ? now
            : before.FromPage ? now with { Host = null }
            : moved ? now
            : now with { Host = before.Host, FromPicture = before.FromPicture };
    }

    /// <summary>Whether two readings show the same page: its title, its own address and what is on it, without the browser's own bar.</summary>
    // Lines read off a picture are never at quite the same place twice, so they are compared as SamePage does.
    public static bool ShowsSamePage(ScreenState then, ScreenState now)
    {
        var (was, seen) = (PageOnly(then), PageOnly(now));
        return then.WindowTitle == now.WindowTitle && PlaceNow.PageAddress(then) == PlaceNow.PageAddress(now) && SamePage.Of(was, seen) is not null
            && ElementFinder.Seen(WithoutLines(was)) == ElementFinder.Seen(WithoutLines(seen));
    }

    private static ScreenState PageOnly(ScreenState screen)
    {
        var (onPage, listed) = (PlaceNow.OnPage(screen), Listed(screen));
        return listed with { Elements = [.. listed.Elements.Where(e => e.Id == 0 || onPage(e))], Texts = [] };
    }

    private static ScreenState WithoutLines(ScreenState screen) =>
        screen with { Elements = [.. screen.Elements.Where(e => e.Role != VisionRoles.ReadText)] };

    private static StepPart OfTyping(TypeStep type, UiElement? field, ScreenState before, ScreenState after, bool isBrowser)
    {
        if (SecretPlaceholder.FindNames(type.Text).Count > 0)
        {
            return Done("Typed, not shown here");
        }

        var same = field is null ? null : ElementFinder.Same(after.Elements, field);
        var now = same ?? InItsPlace(field, before, after);
        var text = now is null ? null : TextInside.Of(now, after);
        var clears = string.IsNullOrWhiteSpace(type.Text);
        if (text is not null && (clears ? string.IsNullOrWhiteSpace(text) : ExactText.Contains(text, type.Text)))
        {
            return Done(clears ? "The field is empty" : "The text is in the field");
        }

        // On the picture nobody looked for the address bar, but the address in it is read at the top.
        if (field is null && isBrowser && UiKnowledge.MeansAddressBar(type.Target) && TestSite.TypedBy(type) is { } site && PlaceNow.InBar(after) == site.Host)
        {
            return Done("The text is in the field");
        }

        // Dots or stars hide what is in the field, and in a box on the picture no text can also mean that it was read outside the box.
        if (text is not null && !text.Any(char.IsLetterOrDigit) && (now!.Source == ElementSource.Vision || !string.IsNullOrWhiteSpace(text)))
        {
            text = null;
        }

        // Without the field itself, the page may be another one: then its old place says nothing.
        return (same is null || text is null ? OtherPage(before, after, isBrowser, typed: true) : null)
            ?? NotSure(text is null ? "VERA can't read this field" : OtherText);
    }

    // A box the model drew isn't in a new reading: it is where it was, while the window keeps its size.
    private static UiElement? InItsPlace(UiElement? field, ScreenState before, ScreenState after) =>
        field is not null && StepRunner.IsDrawnBox(field)
        && before.Elements is [{ Id: 0, Bounds: var was }, ..] && after.Elements is [{ Id: 0, Bounds: var window }, ..]
        && (was.Width, was.Height) == (window.Width, window.Height)
            ? field with { Bounds = field.Bounds with { X = field.Bounds.X + window.X - was.X, Y = field.Bounds.Y + window.Y - was.Y } }
            : null;

    // typed: an address that was just typed is in the address bar before its site is open, so then only the page itself says where it is.
    private static StepPart? OtherPage(ScreenState before, ScreenState after, bool isBrowser, bool typed)
    {
        var (from, to) = (PlaceNow.Of(before, isBrowser), PlaceNow.Of(after, isBrowser));
        var otherTitle = from.Title != to.Title;

        // A site that couldn't be read before may have been open already.
        return to.Host is not null && !to.IsErrorPage && to.Host != from.Host && (from.Host is not null || otherTitle) && (to.FromPage || !typed) ? Done($"Opened {to.Host}")
            : otherTitle || (to.IsErrorPage && !from.IsErrorPage) ? Done("The page changed")
            : null;
    }

    private static bool LooksOther(ScreenState before, ScreenState after) =>
        ElementFinder.Seen(Listed(before)) != ElementFinder.Seen(Listed(after))
        || !Values(before).SequenceEqual(Values(after))
        || (!before.ScreenshotPng.IsEmpty && !after.ScreenshotPng.IsEmpty
            && !ScreenSimilarity.AlmostSame(before.ScreenshotPng, after.ScreenshotPng, ScreenSimilarity.DefaultThreshold));

    // Only what the system lists: on the picture, a value is text that was read, and that can differ without a change.
    private static IEnumerable<string> Values(ScreenState screen) =>
        screen.Elements.Where(e => e.Id >= 1 && e.Source == ElementSource.UiTree).Select(e => e.Value ?? "");

    // A tick is too small to make another picture of the window, so a check box or radio button is also compared by itself.
    // Not a button: its colour changes just because the mouse is over it.
    private static bool WasTicked(UiElement? element, ScreenState before, ScreenState after)
    {
        if (before.ScreenshotPng.IsEmpty || after.ScreenshotPng.IsEmpty
            || element is null || UiKnowledge.Default.KindOf(element.Role)?.Id is not ("check-box" or "radio-button")
            || (ElementFinder.Same(after.Elements, element) ?? InItsPlace(element, before, after)) is not { } now
            || InWindow(element, before) is not { } was || InWindow(now, after) != was)
        {
            return false;
        }

        var area = new ScreenRect(was.X - Edge, was.Y - Edge, was.Width + (2 * Edge), was.Height + (2 * Edge));
        return !ScreenSimilarity.SameArea(before.ScreenshotPng, after.ScreenshotPng, area, before.Elements[0].Bounds.Width);
    }

    // From the window's corner, as the picture is.
    private static ScreenRect? InWindow(UiElement element, ScreenState screen) =>
        screen.Elements is [{ Id: 0, Bounds: var window }, ..] ? element.Bounds with { X = element.Bounds.X - window.X, Y = element.Bounds.Y - window.Y } : null;

    // A box is only in the reading it was drawn on, and a text cursor can be read as a line: neither came or went because of the step.
    // The window comes from the picture too, but it is always there, and readings are compared from its corner.
    private static ScreenState Listed(ScreenState screen) =>
        screen with { Elements = [.. screen.Elements.Where(e => e.Id == 0 || (!StepRunner.IsDrawnBox(e) && !(e.Source == ElementSource.Vision && SamePage.IsCursor(e.Name))))] };

    private static StepPart Done(string text) => new(StepPartKind.Check, PartState.Done, text);

    private static StepPart Failed(string text) => new(StepPartKind.Check, PartState.Failed, text);

    private static StepPart NotSure(string text) => new(StepPartKind.Check, PartState.NotSure, text);
}
