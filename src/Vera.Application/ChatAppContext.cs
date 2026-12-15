using Vera.Core;

namespace Vera.Application;

/// <summary>What the chat model is told about the app the tester picked.</summary>
/// <param name="Name">The process name, e.g. <c>Notepad</c>.</param>
/// <param name="WindowTitle">Empty when the system doesn't share it.</param>
/// <param name="Elements">The window's elements when it was read; empty when it couldn't be read.</param>
/// <param name="ScreenTextKeptBack">VERA read text in the window but keeps it from the model, because the window involves a password.</param>
/// <param name="Problem">Why the window couldn't be read, e.g. it is minimized; null when it was read.</param>
/// <param name="ListedTitle">
/// The title the system's app list showed when the window was read. It is compared with the list later to notice a change,
/// e.g. another browser tab. It can differ from <see cref="WindowTitle"/>, which the adapter reads another way.
/// </param>
/// <param name="Window">The picked window's handle (<see cref="RunningAppInfo.Window"/>); 0 when the system has none.</param>
public sealed record ChatAppContext(
    int ProcessId,
    string Name,
    string WindowTitle,
    IReadOnlyList<UiElement> Elements,
    string? Problem = null,
    string? ListedTitle = null,
    nint Window = 0,
    bool ScreenTextKeptBack = false)
{
    /// <summary>All the text read in the window, also what <see cref="Elements"/> leaves out: a label there says the value beside it is private (#31).</summary>
    public IReadOnlyList<ScreenText> Texts { get; init; } = [];

    /// <summary>Faces and ID cards found in the window, in the elements' space: what a card says about its owner isn't told to a model elsewhere (#31).</summary>
    public IReadOnlyList<FoundPicture> Pictures { get; init; } = [];

    /// <summary>The elements the model can see, without the window itself and the text VERA read.</summary>
    public int ElementCount => Elements.Count(e => e.Id > 0 && !TextLines.Is(e));

    /// <summary>The lines of text VERA read in the window (<see cref="TextLines"/>).</summary>
    public int TextLineCount => Elements.Count(TextLines.Is);
}
