using Vera.Core;
using Vera.Knowledge;

namespace Vera.Application;

/// <summary>Whether an element fits what a step does with it.</summary>
/// <param name="Element">The element as it was picked, or with its kind corrected.</param>
/// <param name="Doubt">Why it may be the wrong one; null when it fits. It goes to the model as an instruction, so it has only VERA's own words, never the element's name or role.</param>
/// <param name="Blocks">It can't be used, even when the model picks it again.</param>
internal sealed record Fit(UiElement Element, string? Doubt = null, bool Blocks = false);

/// <summary>
/// Checks an element the model picked against what VERA knows about kinds of objects and apps, before a step acts on it.
/// Only a box drawn on the picture is checked for its size and place: the system knows what its own elements are.
/// </summary>
internal static class ElementCheck
{
    // From a quarter of the window, a "button" the step writes in is the page.
    private const double PageShare = 0.25;

    /// <param name="description">The step's words for the element.</param>
    /// <param name="use">What the step does with it.</param>
    /// <param name="window">The window, in the element's units; without it, or without its size, the element's size and place aren't checked.</param>
    /// <param name="app">The kind of app the element is in.</param>
    public static Fit Check(UiElement element, string description, StepUse use, ScreenRect? window, AppKind app, UiKnowledge knowledge)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(knowledge);
        ArgumentNullException.ThrowIfNull(app);
        var kind = knowledge.KindOf(element.Role);
        var types = use == StepUse.Type;
        var takesText = kind?.TakesText == true;
        var meansMainPlace = types && knowledge.MeansMainPlace(description);
        var drawnIn = StepRunner.IsDrawnBox(element) && window is { Width: > 0, Height: > 0 } ? window : null;
        var share = drawnIn is null ? 0 : (double)element.Bounds.Width * element.Bounds.Height / ((double)drawnIn.Width * drawnIn.Height);

        // A model may call Notepad's whole page a button named "Document".
        if (drawnIn is not null && types && !takesText && share >= PageShare && meansMainPlace)
        {
            return new Fit(element with { Role = "Document" });
        }

        if (types && !takesText)
        {
            return new Fit(element, $"{(kind is null ? "it" : $"a {Name(kind)}")} can't take text", Blocks: true);
        }

        if (drawnIn is null)
        {
            return new Fit(element);
        }

        if (kind is not null && (share > kind.MaxShare || share < kind.MinShare))
        {
            return new Fit(element, $"it is too {(share > kind.MaxShare ? "big" : "small")} for a {Name(kind)}");
        }

        return meansMainPlace && app.Writes is { } writes && !MainPlaceFinder.IsIn(element.Bounds, drawnIn, writes.Part)
            ? new Fit(element, $"it isn't where {writes.Description} is")
            : new Fit(element);
    }

    private static string Name(ObjectKind kind) => kind.Id.Replace('-', ' ');
}
