namespace Vera.Application.Tests;

public sealed class ChatFilePathTests
{
    [Fact]
    public void A_quoted_path_is_found()
    {
        var found = ChatFilePath.Find("ia \"D:\\my docs\\spec.pdf\" ca context", p => p == "D:\\my docs\\spec.pdf");

        found.ShouldNotBeNull().Path.ShouldBe("D:\\my docs\\spec.pdf");
    }

    [Fact]
    public void An_unquoted_path_with_spaces_is_found()
    {
        var found = ChatFilePath.Find("ia D:\\my docs\\spec.pdf ca context", p => p == "D:\\my docs\\spec.pdf");

        found.ShouldNotBeNull().Path.ShouldBe("D:\\my docs\\spec.pdf");
    }

    [Fact]
    public void A_path_that_does_not_exist_is_ignored() => ChatFilePath.Find("ia D:\\x\\spec.pdf ca context", _ => false).ShouldBeNull();

    [Fact]
    public void The_whole_message_becomes_the_question()
    {
        var found = ChatFilePath.Find("read D:\\x\\spec.pdf.", _ => true);

        found.ShouldBe(new FileCommand("D:\\x\\spec.pdf", null, "read D:\\x\\spec.pdf."));
    }

    [Fact]
    public void A_slash_command_is_left_alone() => ChatFilePath.Find("/file D:\\x\\spec.pdf", _ => true).ShouldBeNull();
}
