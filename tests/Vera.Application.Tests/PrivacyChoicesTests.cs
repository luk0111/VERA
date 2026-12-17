using Vera.Llm;

namespace Vera.Application.Tests;

public sealed class PrivacyChoicesTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "vera-privacy-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string FilePath => Path.Combine(_folder, "VERA", "privacy.json");

    private PrivacyChoices Choices(bool allowUncovered = true) => new(FilePath, allowUncovered);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task An_app_never_asked_has_no_choice() => (await Choices().LoadAsync("Shop", Ct)).ShouldBeNull();

    [Theory]
    [InlineData(CoverKinds.Faces | CoverKinds.Photos)]
    [InlineData(CoverKinds.Default)]
    [InlineData(CoverKinds.None)]
    public async Task A_saved_choice_comes_back(CoverKinds kinds)
    {
        await Choices().SaveAsync("Banking App", kinds, Ct);

        (await Choices().LoadAsync("Banking App", Ct)).ShouldBe(kinds);
    }

    [Fact]
    public async Task Choices_are_per_app()
    {
        await Choices().SaveAsync("Banking App", CoverKinds.Default, Ct);
        await Choices().SaveAsync("Shop", CoverKinds.None, Ct);

        (await Choices().LoadAsync("Banking App", Ct)).ShouldBe(CoverKinds.Default);
        (await Choices().LoadAsync("Shop", Ct)).ShouldBe(CoverKinds.None);
    }

    // Edited by hand: never read as less covering than the tester picked.
    [Theory]
    [InlineData("{not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"apps":null}""")]
    [InlineData("""{"apps":{"Shop":null}}""")]
    [InlineData("""{"apps":{"Shop":["PrivatText","Faces"]}}""")]
    [InlineData("""{"apps":{"Shop":["2"]}}""")]
    public async Task A_broken_file_means_never_asked(string json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        await File.WriteAllTextAsync(FilePath, json, Ct);

        (await Choices().LoadAsync("Shop", Ct)).ShouldBeNull();

        await Choices().SaveAsync("Shop", CoverKinds.Faces, Ct);
        (await Choices().LoadAsync("Shop", Ct)).ShouldBe(CoverKinds.Faces);
    }

    [Fact]
    public async Task A_choice_that_cant_be_saved_doesnt_stop_the_test()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(Path.Combine(_folder, "VERA"), "a file where the folder should be", Ct);

        await Should.NotThrowAsync(() => Choices().SaveAsync("Shop", CoverKinds.None, Ct));
    }

    [Fact]
    public void The_lock_puts_private_text_back()
    {
        Choices(allowUncovered: false).Apply(CoverKinds.Faces).ShouldBe(CoverKinds.PrivateText | CoverKinds.Faces);
        Choices(allowUncovered: true).Apply(CoverKinds.Faces).ShouldBe(CoverKinds.Faces);
    }

    [Fact]
    public void Describe_lists_the_kinds()
    {
        PrivacyChoices.Describe(CoverKinds.Default).ShouldBe("private text, faces, ID cards, codes");
        PrivacyChoices.Describe(CoverKinds.Photos | CoverKinds.Numbers | CoverKinds.Typed).ShouldBe("numbers, typed text, photos");
    }

    [Fact]
    public void Describe_says_nothing_is_covered() => PrivacyChoices.Describe(CoverKinds.None).ShouldBe("NOTHING covered");
}
