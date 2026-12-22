using Microsoft.Extensions.AI;

using Vera.Files;
using Vera.Llm;

namespace Vera.Application.Tests;

/// <summary>Asking the model for steps, with one chance to correct them.</summary>
public sealed class StepRequestTests
{
    private const string Good = "Should I test this?\n<steps>\nclick Insert\nexpect the rectangle\n</steps>";
    private const string Bad = "Sure.\n<steps>\ndance wildly\n</steps>";

    // What Gemini answered to "caută pisici pe Wikipedia…": a plan for a person, with nothing VERA can run.
    private const string InWords = """
        To test that searching for cats on Wikipedia leads to an article with pictures:
        1. Click the search box on the Wikipedia page.
        2. Type "pisici" and press Enter.
        3. Click on the first search result article.
        4. Scroll through the article to look for images.
        5. Expect to see at least one picture in the article.
        """;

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
    public async Task Steps_in_words_are_asked_for_again_as_steps()
    {
        var client = new FakeChatClient(InWords) { LaterReplies = [[Good]] };
        var session = Session(client);

        var proposal = await new StepRequest(session, []).AskAsync("search for cats", Ct, needsSteps: true);

        proposal!.Steps.Count.ShouldBe(2);
        client.Calls.Count.ShouldBe(2);
        client.Calls[1][^1].Text.ShouldContain("between <steps> and </steps>");
        session.History.ShouldNotContain(m => m.Role == ChatRole.Assistant && m.Text.Contains("1. Click"));
    }

    [Fact]
    public async Task Steps_in_words_twice_are_a_problem_and_dont_stay_as_an_example()
    {
        var client = new FakeChatClient(InWords);
        var session = Session(client);

        var proposal = await new StepRequest(session, []).AskAsync("search for cats", Ct, needsSteps: true);

        proposal!.Steps.ShouldBeEmpty();
        proposal.Problem.ShouldNotBeNull();
        client.Calls.Count.ShouldBe(2);
        session.History.ShouldNotContain(m => m.Role == ChatRole.Assistant);
    }

    [Fact]
    public async Task A_reason_for_no_steps_is_kept_when_the_model_says_it_again()
    {
        const string Reason = "I don't see a search box in this window.";
        var client = new FakeChatClient(Reason);

        var proposal = await new StepRequest(Session(client), []).AskAsync("search for cats", Ct, needsSteps: true);

        proposal!.Problem.ShouldBeNull();
        proposal.Text.ShouldBe(Reason);
        client.Calls.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("<task>{ \"goal\": \"g\", \"question\": \"Search for what?\" }</task>")]
    [InlineData(ChatSession.OffTopicReply)]
    public async Task A_question_or_a_refusal_isnt_asked_again(string reply)
    {
        var client = new FakeChatClient(reply);

        var proposal = await new StepRequest(Session(client), []).AskAsync("search", Ct, needsSteps: true);

        proposal!.Problem.ShouldBeNull();
        client.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task In_the_chat_an_answer_in_words_is_an_answer()
    {
        var client = new FakeChatClient(InWords);

        var proposal = await new StepRequest(Session(client), []).AskAsync("how would you test the search?", Ct);

        proposal!.Problem.ShouldBeNull();
        client.Calls.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_next_steps_in_words_are_asked_for_again_too()
    {
        var client = new FakeChatClient(InWords) { LaterReplies = [[Good]] };

        var proposal = await new StepRequest(Session(client), []).AskNextAsync(Ct);

        proposal!.Steps.Count.ShouldBe(2);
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
