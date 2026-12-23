using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>A page whose deleted tests can be brought back until it is left.</summary>
public interface IDeletingPage
{
    /// <summary>What Undo brings back; null when there is nothing.</summary>
    string? DeletedText { get; }

    Command UndoCommand { get; }
}
