using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Viewer.Tests;

public sealed class ThemeViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-theme-vm-" + Guid.NewGuid().ToString("N"));

    private ThemeSettings Settings => new(Path.Combine(_folder, "vision-lab.json"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Starts_from_the_saved_preference()
    {
        Settings.Save(ThemePreference.Dark);

        var theme = new ThemeViewModel(Settings);

        theme.Preference.ShouldBe(ThemePreference.Dark);
        theme.IsDark.ShouldBeTrue();
        theme.IsSystem.ShouldBeFalse();
    }

    [Fact]
    public void Setting_IsLight_saves_and_raises()
    {
        var theme = new ThemeViewModel(Settings);
        var changes = 0;
        var raised = new List<string?>();
        theme.PreferenceChanged += (_, _) => changes++;
        theme.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        theme.IsLight = true;

        changes.ShouldBe(1);
        theme.Preference.ShouldBe(ThemePreference.Light);
        theme.IsSystem.ShouldBeFalse();
        Settings.Load().ShouldBe(ThemePreference.Light);
        raised.ShouldContain(nameof(ThemeViewModel.IsSystem));
        raised.ShouldContain(nameof(ThemeViewModel.IsLight));
    }

    [Fact]
    public void Setting_the_same_value_does_nothing()
    {
        var theme = new ThemeViewModel(Settings);
        var changes = 0;
        theme.PreferenceChanged += (_, _) => changes++;

        theme.IsSystem = true;
        theme.IsLight = false; // A radio button being unchecked doesn't pick anything.

        changes.ShouldBe(0);
        theme.Preference.ShouldBe(ThemePreference.System);
    }
}
