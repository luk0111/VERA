namespace Vera.Application.Tests;

public sealed class UserSettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-settings-tests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string FilePath => Path.Combine(_folder, "settings.json");

    [Fact]
    public async Task Without_a_file_the_defaults_are_used()
    {
        var settings = await new UserSettingsStore(FilePath).LoadAsync(Ct);

        settings.SelectedProfile.ShouldBeNull();
        settings.ShowDetails.ShouldBeFalse();
        settings.PictureOnly.ShouldBeFalse();
        settings.AskBeforeRisky.ShouldBeTrue();
    }

    [Fact]
    public async Task What_is_saved_comes_back()
    {
        var store = new UserSettingsStore(FilePath);
        var settings = new UserSettings("gemini", ShowDetails: true, PictureOnly: true, AskBeforeRisky: false, FloatingIcon: false, IconX: -40, IconY: 12, Notify: false);

        await store.SaveAsync(settings, Ct);

        (await store.LoadAsync(Ct)).ShouldBe(settings);
    }

    // The file the terminal version wrote before there were more settings.
    [Fact]
    public async Task An_older_file_keeps_its_model()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(FilePath, """{"SelectedProfile":"gemini"}""", Ct);

        (await new UserSettingsStore(FilePath).LoadAsync(Ct)).ShouldBe(new UserSettings("gemini"));
    }

    [Fact]
    public async Task A_broken_file_means_the_defaults()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(FilePath, "{ nope", Ct);

        (await new UserSettingsStore(FilePath).LoadAsync(Ct)).ShouldBe(new UserSettings());
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }
}
