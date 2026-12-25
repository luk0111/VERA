using Vera.Core;

namespace Vera.Vision.Frames;

/// <summary>Where a frame comes from: a model call, or <c>/preview</c>, which never calls the model.</summary>
public static class FrameSources
{
    public const string Model = "model";
    public const string Preview = "preview";
    public const string Detection = "detection";
    public const string Locate = "locate";
}

/// <summary>Who drew the boundaries: the UI tree (the numbered elements, today) or the model (computer vision, after #99).</summary>
public static class BoundaryOrigins
{
    public const string UiTree = "uiTree";
    public const string Model = "model";
    public const string Ocr = "ocr";
}

/// <summary>One box on the image the model got, in its pixels.</summary>
public sealed record FrameBoundary(int Id, string Role, string Name, ScreenRect Rect);

/// <summary>What the model answered for a frame.</summary>
/// <param name="Action">e.g. <c>Click</c>.</param>
/// <param name="Target">The element number it chose, if any.</param>
public sealed record FrameAnswer(string Action, int? Target, string Reason);

/// <summary>Everything needed to write a frame.</summary>
/// <param name="Source">One of <see cref="FrameSources"/>.</param>
/// <param name="Stages">The original and the image after each step; the marked image is <paramref name="SentPng"/>.</param>
/// <param name="SentPng">Exactly what the model gets (or would get, for a preview).</param>
/// <param name="Map">From the original screenshot to the processed image.</param>
/// <param name="BoundariesOrigin">One of <see cref="BoundaryOrigins"/>.</param>
public sealed record FrameDraft(
    string Source,
    string WindowTitle,
    IReadOnlyList<StageImage> Stages,
    byte[] SentPng,
    PixelTransform Map,
    string BoundariesOrigin,
    IReadOnlyList<FrameBoundary> Boundaries);

/// <summary>One stage of a saved frame.</summary>
/// <param name="File">The PNG's file name inside the frame's folder.</param>
public sealed record FrameStage(string Name, IReadOnlyDictionary<string, string> Parameters, string File);

/// <summary>A frame read back from disk.</summary>
/// <param name="Folder">The frame's folder, full path.</param>
/// <param name="Stages">Every stage, the marked image (<see cref="SentFile"/>) last.</param>
/// <param name="Answer">Null for a preview, and until the model answers.</param>
public sealed record FrameInfo(
    string Folder,
    DateTimeOffset CreatedAt,
    string Source,
    string WindowTitle,
    IReadOnlyList<FrameStage> Stages,
    string SentFile,
    PixelTransform Map,
    string BoundariesOrigin,
    IReadOnlyList<FrameBoundary> Boundaries,
    FrameAnswer? Answer);

/// <summary>Where frames go. Writing a frame must never stop a test, so implementations don't throw for disk problems they can skip.</summary>
public interface IFrameSink
{
    /// <summary>Saves the frame. Returns its folder, or null when nothing was written (saving is off).</summary>
    string? Write(FrameDraft draft);

    /// <summary>Adds the model's answer to a frame written earlier.</summary>
    void SetAnswer(string frameFolder, FrameAnswer answer);
}

/// <summary>Writes nothing: for tests, and when <c>Vision:Frames:Save</c> is false.</summary>
public sealed class NullFrameSink : IFrameSink
{
    public static NullFrameSink Instance { get; } = new();

    public string? Write(FrameDraft draft) => null;

    public void SetAnswer(string frameFolder, FrameAnswer answer)
    {
    }
}
