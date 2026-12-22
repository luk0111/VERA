using Vera.Core;
using Vera.Knowledge;
using Vera.Vision;

namespace Vera.Application;

/// <summary>Whether an action had an effect: what was typed is in the field, or something on the screen changed. Whether that is what the step was for, only a check can tell.</summary>
internal static class StepEffect
{
    /// <summary>The only answer that says the step did nothing.</summary>
    public const string NothingChanged = "Nothing changed on the screen";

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

        // Dots or stars hide what is in the field, and in a box on the picture no text can also mean that it was read outside the box.
        if (text is not null && !text.Any(char.IsLetterOrDigit) && (now!.Source == ElementSource.Vision || !string.IsNullOrWhiteSpace(text)))
        {
            text = null;
        }

        // Without the field itself, the page may be another one: then its old place says nothing.
        return (same is null || text is null ? OtherPage(before, after, isBrowser, typed: true) : null)
            ?? NotSure(text is null ? "VERA can't read this field" : "The field shows something else");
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
        return to.Host is not null && to.Host != from.Host && (from.Host is not null || otherTitle) && (to.FromPage || !typed) ? Done($"Opened {to.Host}")
            : otherTitle ? Done("The page changed")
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
    private static ScreenState Listed(ScreenState screen) =>
        screen with { Elements = [.. screen.Elements.Where(e => !StepRunner.IsDrawnBox(e) && !(e.Source == ElementSource.Vision && SamePage.IsCursor(e.Name)))] };

    private static StepPart Done(string text) => new(StepPartKind.Check, PartState.Done, text);

    private static StepPart NotSure(string text) => new(StepPartKind.Check, PartState.NotSure, text);
}
