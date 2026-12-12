using Vera.Core;
using Vera.Llm;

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
/// <param name="Found">The kinds of private things in the window, for a model that doesn't run on this computer; null when none or not looked for.</param>
/// <param name="Window">The picked window's handle (<see cref="RunningAppInfo.Window"/>); 0 when the system has none.</param>
public sealed record ChatAppContext(
    int ProcessId,
    string Name,
    string WindowTitle,
    IReadOnlyList<UiElement> Elements,
    string? Problem = null,
    string? ListedTitle = null,
    nint Window = 0,
    bool ScreenTextKeptBack = false,
    IReadOnlySet<PrivateKind>? Found = null)
{
    /// <summary>The elements the model can see, without the window itself and the text VERA read.</summary>
    public int ElementCount => Elements.Count(e => e.Id > 0 && !TextLines.Is(e));

    /// <summary>The kinds of private things found in the window; empty for a model on this computer, which gets everything.</summary>
    public IReadOnlySet<PrivateKind> PrivateFound => Found ?? new HashSet<PrivateKind>();

    /// <summary>The lines of text VERA read in the window (<see cref="TextLines"/>).</summary>
    public int TextLineCount => Elements.Count(TextLines.Is);
}
