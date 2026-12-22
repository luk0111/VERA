using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>What a lookup found.</summary>
/// <param name="Element">The element, or null when it is not there or the model gave up.</param>
/// <param name="Reason">Why, in words for the report.</param>
/// <param name="GaveUp">True when the model could not tell, which is different from "not there".</param>
public sealed record LocateResult(UiElement? Element, string Reason, bool GaveUp)
{
    /// <summary>The places the model compared first; null when it wasn't asked to, or the answer comes from an earlier question.</summary>
    public ComparedPlaces? Compared { get; init; }
}

/// <summary>An adapter that can find one named element on its window by itself.</summary>
public interface ILocatingAdapter : IAppAdapter
{
    /// <summary>
    /// Whether <see cref="LocateAsync"/> works: true when the window is read with OCR and a model is asked where each element is,
    /// false when the model lists every element itself.
    /// </summary>
    bool CanLocate { get; }

    /// <summary>
    /// True when a model listed the latest reading's elements (OCR couldn't run, or the window is read with Vision:Reading ModelList);
    /// false when they are the lines read with OCR, with any box the locator drew since.
    /// </summary>
    bool ListedByModel { get; }

    /// <summary>Finds the element the tester describes on the current window.</summary>
    Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, CancellationToken ct);

    /// <summary>Finds the element as above, telling the model more about it.</summary>
    /// <param name="hint">What more VERA can say about the element; null says nothing.</param>
    Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, LocateHint? hint, CancellationToken ct);

    /// <summary>
    /// Adds an element already known to the latest reading, without asking the model.
    /// Returns false when the window has a different size now, so the box may be wrong.
    /// </summary>
    bool Remember(UiElement element, int windowWidth, int windowHeight);

    /// <summary>
    /// The words of a line of text read with OCR that <paramref name="what"/> names, e.g. "File" in the menu bar "File Edit Selection View", added to the latest
    /// reading so they can be acted on instead of the line's middle. Null when the element isn't such a line of the latest reading, its words' places aren't known,
    /// or the description names the whole line.
    /// </summary>
    UiElement? Narrow(UiElement element, string what);

    /// <summary>The latest reading, including the elements found by <see cref="LocateAsync"/>. Null before the first reading.</summary>
    ScreenState? Latest { get; }
}
