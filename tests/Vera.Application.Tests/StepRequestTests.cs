using Microsoft.Extensions.AI;

using Vera.Files;
using Vera.Llm;

namespace Vera.Application.Tests;

/// <summary>Asking the model for steps, with one chance to correct them.</summary>
public sealed class StepRequestTests
{
    private const string Good = "Should I test this?\n<steps>\nclick Insert\nexpect the rectangle\n</steps>";
    private const string Bad = "Sure.\n<steps>\ndance wildly\n</steps>";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Good_steps_come_back_at_once()
    {
        var client = new FakeChatClient(Good);

        var proposal = await new StepRequest(Session(client), []).AskAsync("insert a rectangle", Ct);

        proposal!.Steps.Select(s => s.ToString()).ShouldBe(["click Insert", "expect the rectangle"]);
        proposal.Text.ShouldBe("Should I test this?");
        client.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Steps_that_cant_be_used_are_corrected_once()
    {
        var client = new FakeChatClient(Bad) { LaterReplies = [[Good]] };
        var told = new List<string>();

        var proposal = await new StepRequest(Session(client), [], onProblem: told.Add).AskAsync("insert a rectangle", Ct);

        proposal!.Problem.ShouldBeNull();
        proposal.Steps.Count.ShouldBe(2);
        told.ShouldHaveSingleItem().ShouldContain("dance wildly");
        client.Calls[1][^1].Text.ShouldContain("VERA can't use those steps");
    }

    [Fact]
    public async Task A_second_bad_answer_keeps_its_problem()
    {
        var client = new FakeChatClient(Bad);

        var proposal = await new StepRequest(Session(client), []).AskAsync("insert a rectangle", Ct);

        proposal!.Steps.ShouldBeEmpty();
        proposal.Problem.ShouldNotBeNull();
        client.Calls.Count.ShouldBe(2);
    }

    [Fact]
    public async Task An_answer_in_json_is_taken_out_of_the_conversation()
    {
        var session = Session(new FakeChatClient("""{"action":"click"}""") { LaterReplies = [[Good]] });

        await new StepRequest(session, []).AskAsync("insert a rectangle", Ct);

        session.History.ShouldNotContain(m => m.Role == ChatRole.Assistant && m.Text.Contains("\"action\""));
    }

    [Fact]
    public async Task A_stopped_reply_gives_nothing()
    {
        var client = new FakeChatClient(Good);

        var proposal = await new StepRequest(Session(client), [], send: (_, _) => Task.FromResult<string?>(null)).AskAsync("insert a rectangle", Ct);

        proposal.ShouldBeNull();
    }

    private static ChatSession Session(IChatClient client) =>
        new(client, new LlmProfile { Provider = "Ollama", DisplayName = "Local", Model = "m" },
            Substitute.For<IConnectionChecker>(), Substitute.For<IFileReader>());
}
