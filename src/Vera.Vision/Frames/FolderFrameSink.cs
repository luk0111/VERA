using System.Globalization;
using System.Text.Json;

namespace Vera.Vision.Frames;

/// <summary>
/// Writes each frame to its own folder under <c>folder</c>: one PNG per stage and <c>frame.json</c>, written last and whole,
/// so a viewer never reads half a frame. Keeps only the newest <c>keep</c> frames.
/// </summary>
public sealed class FolderFrameSink : IFrameSink
{
    private const string MarksStage = "marks";

    private readonly string _folder;
    private readonly int _keep;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    public FolderFrameSink(string folder, int keep, TimeProvider time)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
        ArgumentNullException.ThrowIfNull(time);
        _folder = Path.GetFullPath(folder);
        _keep = keep;
        _time = time;
    }

    public string? Write(FrameDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            var frameFolder = NewFolder(now);

            var stages = new List<FrameDocument.StageEntry>();
            var index = 0;
            foreach (var stage in draft.Stages)
            {
                stages.Add(WritePng(frameFolder, index++, stage.Name, stage.Png, stage.Parameters));
            }

            var sent = WritePng(frameFolder, index, MarksStage, draft.SentPng, null);
            stages.Add(sent);

            var document = new FrameDocument(
                FrameDocument.CurrentSchema,
                now,
                draft.Source,
                draft.WindowTitle,
                stages,
                sent.File,
                new FrameDocument.MapEntry(draft.Map.ScaleX, draft.Map.ScaleY, draft.Map.OffsetX, draft.Map.OffsetY),
                new FrameDocument.BoundariesEntry(
                    draft.BoundariesOrigin,
                    [.. draft.Boundaries.Select(b => new FrameDocument.BoundaryEntry(b.Id, b.Role, b.Name, [b.Rect.X, b.Rect.Y, b.Rect.Width, b.Rect.Height]))]),
                null);
            WriteDocument(frameFolder, document);
            Prune();
            return frameFolder;
        }
    }

    public void SetAnswer(string frameFolder, FrameAnswer answer)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(frameFolder);
        ArgumentNullException.ThrowIfNull(answer);
        lock (_gate)
        {
            var path = Path.Combine(frameFolder, FrameDocument.FileName);
            if (!File.Exists(path))
            {
                return; // Pruned meanwhile.
            }

            var document = JsonSerializer.Deserialize<FrameDocument>(File.ReadAllText(path), FrameDocument.Json);
            if (document is null)
            {
                return;
            }

            WriteDocument(frameFolder, document with { Answer = new FrameDocument.AnswerEntry(answer.Action, answer.Target, answer.Reason) });
        }
    }

    private string NewFolder(DateTimeOffset now)
    {
        Directory.CreateDirectory(_folder);
        var stamp = now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(_folder, $"{stamp}-{n}");
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
                return path;
            }
        }
    }

    private static FrameDocument.StageEntry WritePng(string frameFolder, int index, string name, byte[] png, IReadOnlyDictionary<string, string>? parameters)
    {
        var file = $"{index:00}-{name.ToLowerInvariant()}.png";
        File.WriteAllBytes(Path.Combine(frameFolder, file), png);
        return new FrameDocument.StageEntry(name, parameters, file);
    }

    private static void WriteDocument(string frameFolder, FrameDocument document)
    {
        var path = Path.Combine(frameFolder, FrameDocument.FileName);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(document, FrameDocument.Json));
        File.Move(temp, path, overwrite: true);
    }

    // Only folders that are frames are ever deleted, so a wrong Folder setting can't empty another folder.
    private void Prune()
    {
        var frames = Directory.GetDirectories(_folder)
            .Where(d => File.Exists(Path.Combine(d, FrameDocument.FileName)))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .Skip(_keep);
        foreach (var old in frames)
        {
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (IOException)
            {
                // A viewer may have a file open; it goes next time.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
