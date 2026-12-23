namespace Vera.Application.Tests;

public sealed class WholeFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vera-whole-file-").FullName;

    // Another window can delete it between the look and the write.
    [Fact]
    public void Replacing_a_file_that_is_gone_doesnt_bring_it_back()
    {
        Should.Throw<FileNotFoundException>(() => WholeFile.Replace(Path.Combine(_folder, "gone.json"), "new"));

        Directory.GetFiles(_folder).ShouldBeEmpty();
    }

    [Fact]
    public void Replacing_a_file_leaves_only_the_new_one()
    {
        var path = Path.Combine(_folder, "test.json");
        File.WriteAllText(path, "old");

        WholeFile.Replace(path, "new");

        Directory.GetFiles(_folder).ShouldBe([path]);
        File.ReadAllText(path).ShouldBe("new");
    }

    // Windows can fail with the old file already under the backup's name.
    [Fact]
    public void A_replace_that_failed_half_way_gets_the_old_file_back()
    {
        var path = Path.Combine(_folder, "test.json");
        File.WriteAllText(path + ".bak", "old");

        WholeFile.Restore(path, path + ".bak");

        Directory.GetFiles(_folder).ShouldBe([path]);
        File.ReadAllText(path).ShouldBe("old");
    }

    [Fact]
    public void A_file_that_kept_its_name_is_left_as_it_is()
    {
        var path = Path.Combine(_folder, "test.json");
        File.WriteAllText(path, "new");
        File.WriteAllText(path + ".bak", "old");

        WholeFile.Restore(path, path + ".bak");

        File.ReadAllText(path).ShouldBe("new");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
