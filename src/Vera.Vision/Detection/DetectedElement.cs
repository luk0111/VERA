using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>One element a detector found on a screenshot.</summary>
/// <param name="Role">What kind of element it is, for example "button".</param>
/// <param name="Name">The text or label it shows.</param>
/// <param name="Bounds">Where it is, in pixels of the original screenshot.</param>
public sealed record DetectedElement(string Role, string Name, ScreenRect Bounds);
