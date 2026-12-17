using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>What a lookup found.</summary>
/// <param name="Element">The element, or null when it is not there or the model gave up.</param>
/// <param name="Reason">Why, in words for the report.</param>
/// <param name="GaveUp">True when the model could not tell, which is different from "not there".</param>
public sealed record LocateResult(UiElement? Element, string Reason, bool GaveUp);

/// <summary>An adapter that can find one named element on its window by itself.</summary>
public interface ILocatingAdapter : IAppAdapter
{
    /// <summary>
    /// Whether <see cref="LocateAsync"/> works: true when the window is read with OCR and a model is asked where each element is,
    /// false when the model lists every element itself.
    /// </summary>
    bool CanLocate { get; }

    /// <summary>Finds the element the tester describes on the current window.</summary>
    Task<LocateResult> LocateAsync(string what, LocateCare care, bool wantsField, CancellationToken ct);

    /// <summary>
    /// Adds an element already known to the latest reading, without asking the model.
    /// Returns false when the window has a different size now, so the box may be wrong.
    /// </summary>
    bool Remember(UiElement element, int windowWidth, int windowHeight);

    /// <summary>The latest reading, including the elements found by <see cref="LocateAsync"/>. Null before the first reading.</summary>
    ScreenState? Latest { get; }
}
