using System.Text;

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_is_read_as_it_was_written(bool hasMark)
    {
        var path = Path.Combine(_folder, "test.json");
        File.WriteAllText(path, "„ă” 😀\r\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: hasMark));

        WholeFile.Read(path).ShouldBe("„ă” 😀\r\n");
    }

    [Fact]
    public void A_new_file_takes_the_next_name_when_one_is_taken()
    {
        var when = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

        var first = WholeFile.WriteNew(_folder, when, "one");
        var second = WholeFile.WriteNew(_folder, when, "two");

        second.ShouldBe(Path.Combine(_folder, "20261223-090000-2.json"));
        File.ReadAllText(first).ShouldBe("one");
        File.ReadAllText(second).ShouldBe("two");
    }

    [Fact]
    public void A_move_to_a_taken_name_leaves_both_files()
    {
        var from = Path.Combine(_folder, "from.tmp");
        var to = Path.Combine(_folder, "to.json");
        File.WriteAllText(from, "new");
        File.WriteAllText(to, "old");

        WholeFile.TryMoveInOneStep(from, to).ShouldBeFalse();

        File.ReadAllText(from).ShouldBe("new");
        File.ReadAllText(to).ShouldBe("old");
    }

    // Taken for a taken name, it would try one name after another for ever.
    [Fact]
    public void A_move_that_failed_with_the_name_free_is_an_error()
    {
        Should.Throw<IOException>(() => WholeFile.TryMoveInOneStep(Path.Combine(_folder, "gone.tmp"), Path.Combine(_folder, "to.json")));
    }

    // 250 is near the most a name can be, so nothing can be added to it.
    [Fact]
    public void A_file_with_a_long_name_can_be_written()
    {
        var path = Path.Combine(_folder, new string('a', 245) + ".html");

        WholeFile.Write(path, "new");

        Directory.GetFiles(_folder).ShouldBe([path]);
    }

    [Fact]
    public void A_problem_names_the_file_that_was_to_be_written()
    {
        var path = Path.Combine(_folder, "gone", "report.html");

        var problem = Should.Throw<DirectoryNotFoundException>(() => WholeFile.Write(path, "new"));

        problem.Message.ShouldContain(path);
        problem.Message.ShouldNotContain(".tmp");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);
}
