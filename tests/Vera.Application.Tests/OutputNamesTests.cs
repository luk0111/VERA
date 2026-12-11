namespace Vera.Application.Tests;

public sealed class OutputNamesTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 11, 10, 30, 5);

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-names-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_free_name_is_the_time_alone()
    {
        Path.GetFileName(OutputNames.NewRunFolder(_output, Now)).ShouldBe("20261211-103005");
        Path.GetFileName(OutputNames.NewFindFile(_output, Now)).ShouldBe("find-20261211-103005.png");
    }

    [Fact]
    public void A_taken_name_gets_the_next_number()
    {
        var folders = new[] { OutputNames.NewRunFolder(_output, Now), OutputNames.NewRunFolder(_output, Now), OutputNames.NewRunFolder(_output, Now) };
        var files = new[] { OutputNames.NewFindFile(_output, Now), OutputNames.NewFindFile(_output, Now) };

        folders.Select(Path.GetFileName).ShouldBe(["20261211-103005", "20261211-103005-2", "20261211-103005-3"]);
        folders.ShouldAllBe(f => Directory.Exists(f));
        files.Select(Path.GetFileName).ShouldBe(["find-20261211-103005.png", "find-20261211-103005-2.png"]);
        files.ShouldAllBe(f => File.Exists(f));
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }
}
