using System.Collections.ObjectModel;

using Vera.Vision.Frames;

namespace Vera.Vision.Viewer.ViewModels;

public enum ViewMode
{
    /// <summary>The image after each step.</summary>
    Stages,

    /// <summary>The processed image and the same image with boundaries, with a slider between them.</summary>
    Compare,
}

/// <summary>
/// The frames in a folder, newest first. Knows only the frame format (<see cref="FrameStore"/>), never VERA's settings or models,
/// so the console's frames, the future Avalonia app and any other UI can all use it.
/// </summary>
public sealed class FrameBrowserViewModel : ObservableObject
{
    private string _folder;
    private FrameViewModel? _selected;
    private ViewMode _mode = ViewMode.Stages;

    public FrameBrowserViewModel(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _folder = Path.GetFullPath(folder);
        Refresh();
    }

    public string Folder
    {
        get => _folder;
        set
        {
            if (Set(ref _folder, Path.GetFullPath(value)))
            {
                Frames.Clear();
                Selected = null;
                Refresh();
                Raise(nameof(Status));
                Raise(nameof(IsEmpty));
            }
        }
    }

    public ObservableCollection<FrameViewModel> Frames { get; } = [];

    public FrameViewModel? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public ViewMode Mode
    {
        get => _mode;
        set
        {
            if (Set(ref _mode, value))
            {
                Raise(nameof(IsStages));
                Raise(nameof(IsCompare));
                Raise(nameof(ModeIndex));
            }
        }
    }

    /// <summary>The selected tab: 0 Stages, 1 Compare.</summary>
    public int ModeIndex
    {
        get => (int)Mode;
        set => Mode = value == 1 ? ViewMode.Compare : ViewMode.Stages;
    }

    public bool IsStages
    {
        get => Mode == ViewMode.Stages;
        set
        {
            if (value)
            {
                Mode = ViewMode.Stages;
            }
        }
    }

    public bool IsCompare
    {
        get => Mode == ViewMode.Compare;
        set
        {
            if (value)
            {
                Mode = ViewMode.Compare;
            }
        }
    }

    /// <summary>True when the folder has no frames yet: the view shows how to make one.</summary>
    public bool IsEmpty => Frames.Count == 0;

    /// <summary>"3 frames in C:\...\runs\vision", or why there are none.</summary>
    public string Status => Frames.Count == 0
        ? $"No frames yet in {Folder}. Use /preview or Find in VERA."
        : $"{Frames.Count} frames in {Folder}";

    /// <summary>
    /// Reads the folder again: adds new frames, drops pruned ones, and updates a frame whose answer arrived.
    /// Follows the newest frame when nothing older was picked.
    /// </summary>
    public void Refresh()
    {
        var followNewest = Selected is null || (Frames.Count > 0 && ReferenceEquals(Selected, Frames[0]));
        var read = FrameStore.List(Folder);
        var byFolder = Frames.ToDictionary(f => f.Folder, StringComparer.Ordinal);

        var next = read.Select(info =>
        {
            if (!byFolder.TryGetValue(info.Folder, out var known))
            {
                return new FrameViewModel(info);
            }

            known.SetAnswer(info.Answer); // In place, so what is being looked at stays put.
            return known;
        }).ToList();

        if (next.SequenceEqual(Frames))
        {
            return;
        }

        var selectedFolder = Selected?.Folder;
        Frames.Clear();
        foreach (var frame in next)
        {
            Frames.Add(frame);
        }

        Selected = followNewest
            ? Frames.FirstOrDefault()
            : Frames.FirstOrDefault(f => f.Folder == selectedFolder) ?? Frames.FirstOrDefault();
        Raise(nameof(Status));
        Raise(nameof(IsEmpty));
    }
}
