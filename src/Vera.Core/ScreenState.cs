namespace Vera.Core;

/// <summary>What VERA sees at one moment: the window, its numbered elements, a screenshot, and any signals.</summary>
/// <param name="ScreenshotPng">The window as a PNG, without the numbers drawn on it.</param>
/// <param name="Texts">Everything read off the screen, with boxes, for checks and the judge's evidence. Only what is worth clicking also becomes an element. Empty when nothing read text.</param>
public sealed record ScreenState(
    string WindowTitle,
    IReadOnlyList<UiElement> Elements,
    ReadOnlyMemory<byte> ScreenshotPng,
    IReadOnlyList<AppSignal> Signals,
    IReadOnlyList<ScreenText>? Texts = null)
{
    public IReadOnlyList<ScreenText> Texts { get; init; } = Texts ?? [];
}