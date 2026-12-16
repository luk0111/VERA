using System.Globalization;

using Vera.Vision.Frames;

namespace Vera.Vision.Viewer.ViewModels;

/// <summary>One frame: what VERA sent (or would send) to the model at one moment.</summary>
public sealed class FrameViewModel : ObservableObject
{
    private StageViewModel? _selectedStage;
    private double _compareSplit = 0.5;
    private readonly IReadOnlyList<FrameBoundary> _boundaries;
    private FrameAnswer? _answer;

    public FrameViewModel(FrameInfo frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Folder = frame.Folder;
        CreatedAt = frame.CreatedAt;
        Source = frame.Source;
        WindowTitle = frame.WindowTitle;
        _answer = frame.Answer;
        _boundaries = frame.Boundaries;
        Stages = [.. frame.Stages.Select(s => new StageViewModel(s.Name, StageViewModel.Describe(s.Name, s.Parameters), Path.Combine(frame.Folder, s.File)))];
        _selectedStage = Stages.Count > 0 ? Stages[^1] : null;

        // The last image before the marks: what the steps made, without the numbers.
        var sentIndex = frame.Stages.ToList().FindIndex(s => s.File == frame.SentFile);
        ProcessedImagePath = Stages.Count == 0 ? "" : Stages[sentIndex > 0 ? sentIndex - 1 : Math.Max(0, Stages.Count - 1)].ImagePath;
        BoundariesOrigin = frame.BoundariesOrigin;
        Boundaries = MakeBoundaries();
    }

    public string Folder { get; }

    public DateTimeOffset CreatedAt { get; }

    /// <summary>e.g. <c>15:01:21  model  ✓</c>, for the frame list.</summary>
    public string Title => string.Create(CultureInfo.InvariantCulture, $"{CreatedAt.ToLocalTime():HH:mm:ss}  {Source}{(HasAnswer ? "  ✓" : "")}");

    public string Source { get; }

    /// <summary>True for a model call or a detection, false for a <c>/preview</c>; the list shows them in different colours.</summary>
    public bool IsModel => Source is FrameSources.Model or FrameSources.Detection;

    /// <summary>e.g. <c>15:01:21</c>.</summary>
    public string Time => CreatedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>The steps in order, e.g. <c>original → Grayscale → Resize → marks</c>.</summary>
    public string ChainText => string.Join(" → ", Stages.Select(s => s.Name));

    /// <summary>e.g. <c>23 boundaries · from the UI tree</c>.</summary>
    public string BoundariesText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Boundaries.Count} {(Boundaries.Count == 1 ? "boundary" : "boundaries")} · {(BoundariesOrigin == BoundaryOrigins.Model ? "found by the model" : "from the UI tree")}");

    public string WindowTitle { get; }

    public bool HasAnswer => _answer is not null;

    /// <summary>e.g. <c>Click 3: It is the Save button</c>; empty for a preview or before the model answered.</summary>
    public string AnswerText => _answer is { } a
        ? (a.Target is { } t ? string.Create(CultureInfo.InvariantCulture, $"{a.Action} {t}: {a.Reason}") : $"{a.Action}: {a.Reason}")
        : "";

    /// <summary>The original, one per step, and the marked image last.</summary>
    public IReadOnlyList<StageViewModel> Stages { get; }

    public StageViewModel? SelectedStage
    {
        get => _selectedStage;
        set => Set(ref _selectedStage, value);
    }

    /// <summary>The image after the last step, before the marks. Compare draws the boundaries on it.</summary>
    public string ProcessedImagePath { get; }

    /// <summary>Who drew the boundaries: <c>uiTree</c> today, <c>model</c> once computer vision finds them.</summary>
    public string BoundariesOrigin { get; }

    public IReadOnlyList<BoundaryViewModel> Boundaries { get; private set; }

    /// <summary>Where the compare slider is, 0 (all plain) to 1 (all with boundaries).</summary>
    public double CompareSplit
    {
        get => _compareSplit;
        set => Set(ref _compareSplit, Math.Clamp(value, 0, 1));
    }

    /// <summary>
    /// The model's answer arrived after the frame was shown. Updates this frame in place, so the stage
    /// being looked at and the compare slider stay where they are.
    /// </summary>
    public void SetAnswer(FrameAnswer? answer)
    {
        if (Equals(_answer, answer))
        {
            return;
        }

        _answer = answer;
        Boundaries = MakeBoundaries();
        Raise(nameof(HasAnswer));
        Raise(nameof(AnswerText));
        Raise(nameof(Title));
        Raise(nameof(Boundaries));
    }

    private BoundaryViewModel[] MakeBoundaries() =>
    [
        .. _boundaries.Select(b => new BoundaryViewModel(
            b.Id,
            string.Create(CultureInfo.InvariantCulture, $"{b.Id} {b.Role} \"{b.Name}\""),
            b.Rect.X,
            b.Rect.Y,
            b.Rect.Width,
            b.Rect.Height,
            _answer?.Target == b.Id)),
    ];
}
