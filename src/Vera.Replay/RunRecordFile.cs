using System.Text.Encodings.Web;
using System.Text.Json;

namespace Vera.Replay;

/// <summary>Saves and reads a <see cref="RunRecord"/> as <see cref="Name"/> in a run's folder.</summary>
public static class RunRecordFile
{
    public const string Name = "run.json";

    // Indented and with letters as they are, so a tester can read it; it stays on this computer.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static void Save(string folder, RunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, Name), JsonSerializer.Serialize(record, Options));
    }

    /// <exception cref="FileNotFoundException">The folder has no record.</exception>
    /// <exception cref="JsonException">The record can't be read.</exception>
    public static RunRecord Load(string folder) =>
        JsonSerializer.Deserialize<RunRecord>(File.ReadAllText(Path.Combine(folder, Name)), Options)
        ?? throw new JsonException($"{Path.Combine(folder, Name)} is empty.");
}
