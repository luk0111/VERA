namespace Vera.Core;

/// <summary>A line of text read off the screen, e.g. by text recognition (OCR), and where it is.</summary>
/// <param name="Bounds">
/// In <see cref="ScreenState.Texts"/>, the same space as <see cref="UiElement.Bounds"/> (the window's corner added).
/// From an <see cref="ITextReader"/>, in the picture's own pixels.
/// </param>
/// <param name="Confidence">How sure the reader is, from 0 to 1.</param>
public sealed record ScreenText(string Text, ScreenRect Bounds, double Confidence);
