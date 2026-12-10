using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vera.Vision.Frames;

/// <summary>
/// The layout of <c>frame.json</c>, schema 1. It is the only link between VERA and any viewer, so change it only
/// by adding fields; a breaking change needs a new <see cref="Schema"/>.
/// </summary>
internal sealed record FrameDocument(
    int Schema,
    DateTimeOffset CreatedAt,
    string Source,
    string WindowTitle,
    IReadOnlyList<FrameDocument.StageEntry> Stages,
    string Sent,
    FrameDocument.MapEntry Map,
    FrameDocument.BoundariesEntry Boundaries,
    FrameDocument.AnswerEntry? Answer)
{
    public const int CurrentSchema = 1;

    public const string FileName = "frame.json";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    internal sealed record StageEntry(string Name, IReadOnlyDictionary<string, string>? Parameters, string File);

    internal sealed record MapEntry(double ScaleX, double ScaleY, double OffsetX, double OffsetY);

    internal sealed record BoundariesEntry(string Origin, IReadOnlyList<BoundaryEntry> Items);

    /// <param name="Rect">X, Y, width, height in pixels of the sent image.</param>
    internal sealed record BoundaryEntry(int Id, string Role, string Name, int[] Rect);

    internal sealed record AnswerEntry(string Action, int? Target, string Reason);
}
