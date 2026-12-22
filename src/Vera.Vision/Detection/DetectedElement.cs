using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>One element a detector found on a screenshot.</summary>
/// <param name="Role">What kind of element it is, for example "button".</param>
/// <param name="Name">The text or label it shows.</param>
/// <param name="Bounds">Where it is, in pixels of the original screenshot.</param>
/// <param name="Words">For a line of text read with OCR, where each of its words is, in the same pixels; null when not known.</param>
public sealed record DetectedElement(string Role, string Name, ScreenRect Bounds, IReadOnlyList<TextPiece>? Words = null);
