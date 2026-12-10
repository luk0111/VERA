using System.Text.Json;

using Vera.Core;

namespace Vera.Vision.Frames;

/// <summary>Reads frames written by <see cref="FolderFrameSink"/>. Used by viewers; knows nothing about VERA's settings or models.</summary>
public static class FrameStore
{
    /// <summary>Every readable frame in <paramref name="folder"/>, newest first. Frames still being written, or broken, are skipped.</summary>
    public static IReadOnlyList<FrameInfo> List(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        return [.. Directory.GetDirectories(folder)
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .Select(Read)
            .OfType<FrameInfo>()];
    }

    /// <summary>One frame, or null when its <c>frame.json</c> is missing, unreadable or of another schema.</summary>
    public static FrameInfo? Read(string frameFolder)
    {
        ArgumentNullException.ThrowIfNull(frameFolder);
        try
        {
            var path = Path.Combine(frameFolder, FrameDocument.FileName);
            if (!File.Exists(path))
            {
                return null;
            }

            var d = JsonSerializer.Deserialize<FrameDocument>(File.ReadAllText(path), FrameDocument.Json);
            if (d is null || d.Schema != FrameDocument.CurrentSchema || d.Stages is null || d.Map is null || d.Boundaries?.Items is null || d.Sent is null
                || d.Stages.Any(s => s?.Name is null || s.File is null))
            {
                return null;
            }

            return new FrameInfo(
                Path.GetFullPath(frameFolder),
                d.CreatedAt,
                d.Source ?? "",
                d.WindowTitle ?? "",
                [.. d.Stages.Select(s => new FrameStage(s.Name, s.Parameters ?? new Dictionary<string, string>(), s.File))],
                d.Sent,
                new PixelTransform(d.Map.ScaleX, d.Map.ScaleY, d.Map.OffsetX, d.Map.OffsetY),
                d.Boundaries.Origin ?? BoundaryOrigins.UiTree,
                [.. d.Boundaries.Items.Where(b => b?.Rect is { Length: 4 }).Select(b => new FrameBoundary(b.Id, b.Role ?? "", b.Name ?? "", new ScreenRect(b.Rect[0], b.Rect[1], b.Rect[2], b.Rect[3])))],
                d.Answer is null ? null : new FrameAnswer(d.Answer.Action ?? "", d.Answer.Target, d.Answer.Reason ?? ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
