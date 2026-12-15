using System.Text.Json;
using System.Text.Json.Nodes;

namespace Vera.Vision.Viewer.Theming;

/// <summary>
/// Remembers the theme between runs in a tiny JSON file, e.g. <c>{"theme":"Dark"}</c>.
/// A missing or broken file means <see cref="ThemePreference.System"/>, and saving never throws:
/// a theme that can't be remembered must not stop the Lab.
/// </summary>
public sealed class ThemeSettings(string filePath)
{
    private const string Key = "theme";

    /// <summary><c>%AppData%\VERA\vision-lab.json</c> on Windows, <c>~/.config/VERA/vision-lab.json</c> on Linux and macOS.</summary>
    public static string DefaultPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VERA", "vision-lab.json");

    public string FilePath { get; } = filePath;

    public ThemePreference Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return ThemePreference.System;
            }

            var value = JsonNode.Parse(File.ReadAllText(FilePath)) is JsonObject json && json[Key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            return value is not null
                && !value.All(char.IsDigit)
                && Enum.TryParse<ThemePreference>(value, ignoreCase: true, out var preference)
                && Enum.IsDefined(preference)
                ? preference
                : ThemePreference.System;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return ThemePreference.System;
        }
    }

    public void Save(ThemePreference preference)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, new JsonObject { [Key] = preference.ToString() }.ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Not remembered this time; the switch still works for this run.
        }
    }
}
