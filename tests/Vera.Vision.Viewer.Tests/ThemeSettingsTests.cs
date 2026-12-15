using Vera.Vision.Viewer.Theming;

namespace Vera.Vision.Viewer.Tests;

public sealed class ThemeSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-theme-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_folder, "VERA", "vision-lab.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Load_without_a_file_is_System() => new ThemeSettings(FilePath).Load().ShouldBe(ThemePreference.System);

    [Theory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    [InlineData(ThemePreference.System)]
    public void Save_then_Load_round_trips(ThemePreference preference)
    {
        new ThemeSettings(FilePath).Save(preference);

        new ThemeSettings(FilePath).Load().ShouldBe(preference);
    }

    [Fact]
    public void Save_creates_the_folder()
    {
        new ThemeSettings(FilePath).Save(ThemePreference.Dark);

        File.ReadAllText(FilePath).ShouldContain("\"Dark\"");
    }

    [Theory]
    [InlineData("{\"theme\":\"Purple\"}")]
    [InlineData("{\"theme\":\"7\"}")]
    [InlineData("not json")]
    [InlineData("")]
    [InlineData("[1,2]")]
    public void Load_of_unknown_or_broken_content_is_System(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, content);

        new ThemeSettings(FilePath).Load().ShouldBe(ThemePreference.System);
    }

    [Fact]
    public void Save_into_an_unwritable_place_does_not_throw()
    {
        Directory.CreateDirectory(_folder);
        var file = Path.Combine(_folder, "a-file");
        File.WriteAllText(file, "x");

        Should.NotThrow(() => new ThemeSettings(Path.Combine(file, "x", "vision-lab.json")).Save(ThemePreference.Light));
    }

    [Fact]
    public void The_default_path_is_under_the_user_profile() =>
        ThemeSettings.DefaultPath.ShouldEndWith(Path.Combine("VERA", "vision-lab.json"));
}
