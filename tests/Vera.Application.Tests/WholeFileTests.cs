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

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
