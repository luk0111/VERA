namespace Vera.Core;

/// <summary>Sees and drives one app. One implementation per platform (desktop, web, remote). Disposing closes or detaches from the app.</summary>
public interface IAppAdapter : IAsyncDisposable
{
    /// <summary>Starts the app from <see cref="AppTarget.Location"/>, or attaches to <see cref="AppTarget.ProcessId"/> when it is set.</summary>
    Task StartAsync(AppTarget target, CancellationToken ct);

    /// <summary>Reads the current window into numbered elements, a screenshot and signals. Element ids are only valid for this state.</summary>
    Task<ScreenState> GetScreenStateAsync(CancellationToken ct);

    /// <summary>Clicks the element with this id from the latest <see cref="GetScreenStateAsync"/>.</summary>
    Task ClickAsync(int elementId, CancellationToken ct);

    /// <summary>Right-clicks the element, e.g. to open its context menu.</summary>
    Task RightClickAsync(int elementId, CancellationToken ct);

    /// <summary>Double-clicks the element, e.g. to open a file or select a word.</summary>
    Task DoubleClickAsync(int elementId, CancellationToken ct);

    /// <summary>Types <paramref name="text"/> into the element. The text is already resolved: it contains no secret placeholders.</summary>
    Task TypeAsync(int elementId, string text, CancellationToken ct);

    /// <summary>Presses keys, e.g. <c>Enter</c> or <c>Ctrl+S</c>.</summary>
    Task PressKeyAsync(string keys, CancellationToken ct);

    /// <summary>Scrolls inside the element by wheel notches: positive <paramref name="deltaY"/> scrolls down, positive <paramref name="deltaX"/> right.</summary>
    Task ScrollAsync(int elementId, int deltaY, int deltaX, CancellationToken ct);

    /// <summary>Drags one element and drops it on another, both from the latest <see cref="GetScreenStateAsync"/>.</summary>
    Task DragAsync(int fromElementId, int toElementId, CancellationToken ct);

    /// <summary>Rests the pointer on the element, so its tooltip or hover menu shows in the next reading.</summary>
    Task HoverAsync(int elementId, CancellationToken ct);
}