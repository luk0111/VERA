namespace Vera.Core;

/// <summary>
/// Sees and drives one app. One implementation per platform (desktop, web, remote) and way of looking (<see cref="InteractionMode"/>).
/// Disposing closes or detaches from the app.
/// Every action aims at an <see cref="ActionTarget"/> of the latest <see cref="GetScreenStateAsync"/>. An action that can't be done there,
/// e.g. its element is gone, throws <see cref="ActionFailedException"/>: that step failed. <see cref="InvalidOperationException"/> means
/// the app itself is gone or can't be used.
/// </summary>
public interface IAppAdapter : IAsyncDisposable
{
    /// <summary>Starts the app from <see cref="AppTarget.Location"/>, or attaches to <see cref="AppTarget.ProcessId"/> when it is set.</summary>
    Task StartAsync(AppTarget target, CancellationToken ct);

    /// <summary>Reads the current window into numbered elements, a screenshot, texts and signals. Element ids are only valid for this state.</summary>
    Task<ScreenState> GetScreenStateAsync(CancellationToken ct);

    /// <summary>
    /// Whether a part of the window looks other than in the latest reading. It only takes a new picture and reads nothing, so it is quick: a page can go on
    /// while a model is asked about it.
    /// </summary>
    /// <param name="area">In the units of the reading's elements, e.g. an element's bounds.</param>
    Task<bool> HasChangedAsync(ScreenRect area, CancellationToken ct);

    /// <summary>Clicks the target: a left click, a right click (e.g. for a context menu) or a double click (e.g. to open a file or select a word).</summary>
    Task ClickAsync(ActionTarget target, ClickKind kind, CancellationToken ct);

    /// <summary>Types <paramref name="text"/> into the target. The text is already resolved: it contains no secret placeholders.</summary>
    Task TypeAsync(ActionTarget target, string text, CancellationToken ct);

    /// <summary>
    /// Types <paramref name="text"/> where the focus is, e.g. in a browser's address bar after <c>Ctrl+T</c>. Unlike <see cref="TypeAsync"/> it clicks and selects nothing,
    /// so text that is there already stays.
    /// </summary>
    Task TypeAtFocusAsync(string text, CancellationToken ct);

    /// <summary>Presses keys, e.g. <c>Enter</c> or <c>Ctrl+S</c>.</summary>
    Task PressKeyAsync(string keys, CancellationToken ct);

    /// <summary>
    /// Scrolls over the target by wheel notches: positive <paramref name="deltaY"/> scrolls down, positive <paramref name="deltaX"/> right.
    /// Element 0, the window, scrolls the whole window.
    /// </summary>
    Task ScrollAsync(ActionTarget target, int deltaY, int deltaX, CancellationToken ct);

    /// <summary>Drags from one target and drops on the other.</summary>
    Task DragAsync(ActionTarget source, ActionTarget destination, CancellationToken ct);

    /// <summary>Rests the pointer on the target, so its tooltip or hover menu shows in the next reading.</summary>
    Task HoverAsync(ActionTarget target, CancellationToken ct);

    /// <summary>
    /// Closes the app, runs <see cref="AppTarget.ResetCommand"/> and starts it again, so a replay begins from clean data.
    /// </summary>
    /// <exception cref="NotSupportedException">The adapter can't start apps yet.</exception>
    Task RestartAsync(CancellationToken ct);
}
