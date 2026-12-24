using Microsoft.Extensions.AI;

using Vera.Core;
using Vera.Files;
using Vera.Llm;

namespace Vera.Application.Tests;

/// <summary>One test of one app from the question to the result, with a made-up app and no screen.</summary>
public sealed class TestSessionTests : IDisposable
{
    private const string TwoSteps = "I'll check it.\n<steps>\npress enter\nexpect title contains \"cats\"\n</steps>";
    private const string LooksAgain = "First this.\n<steps>\npress tab\nlook again\n</steps>";
    private const string WrongTitle = "Sure.\n<steps>\nexpect title contains \"dogs\"\n</steps>";

    private static readonly ConfiguredModel Model = new("local", "Ollama", "Local", "m", false, "");

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-session-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly IRunningAppSource _apps = Substitute.For<IRunningAppSource>();
    private readonly Screen _screen = new();

    public TestSessionTests()
    {
        _apps.List().Returns([]);
        var window = new UiElement(0, "Window", "Shop - cats", new ScreenRect(0, 0, 400, 300), true, "window");
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Shop - cats", [window], Png(), []));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_model_sees_the_app_and_what_to_test()
    {
        TestSession? session = null;
        var wasWriting = false;
        var client = new FakeChatClient(TwoSteps) { AfterChunk = _ => wasWriting = session!.IsWriting };

        session = Session(client);
        session.IsWriting.ShouldBeFalse();
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);
        wasWriting.ShouldBeTrue();
        session.IsWriting.ShouldBeFalse();

        proposal.Steps.Count.ShouldBe(2);
        client.Calls[0][0].Text.ShouldContain("Shop - cats");
        client.Calls[0][^1].Text.ShouldContain("Search for cats");
    }

    [Fact]
    public async Task An_app_that_cant_be_read_says_why()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is closed."));

        var error = await Should.ThrowAsync<InvalidOperationException>(() => Session(new FakeChatClient(TwoSteps)).WriteStepsAsync("Search", Ct));

        error.Message.ShouldBe("The app is closed.");
    }

    [Fact]
    public async Task A_test_that_works_passes_and_tells_every_step()
    {
        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter", "expect title contains \"cats\""), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Problem.ShouldBeNull();
        result.Steps.Select(s => s.Result!.Outcome).ShouldBe([StepOutcome.Done, StepOutcome.Done]);
        _screen.Finished.Select(s => s.Number).ShouldBe([1, 2]);
        _screen.Activities.ShouldContain(a => a.Number == 2);
    }

    [Fact]
    public async Task A_check_that_doesnt_hold_is_a_found_problem_and_the_rest_isnt_run()
    {
        var result = await Session(new FakeChatClient()).RunAsync(Plan("expect title contains \"dogs\"", "press enter"), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Failed);
        result.Problem.ShouldBe(result.Steps[0].Result!.Message);
        result.Steps[1].Result.ShouldBeNull();
    }

    [Fact]
    public async Task Later_steps_are_numbered_after_the_first_ones()
    {
        var client = new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] };
        var session = Session(client);
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, false, Ct);

        result.Verdict.ShouldBe(Verdict.Passed);
        result.Steps.Select(s => s.Step.ToString()).ShouldBe(["press tab", "press enter", "expect title contains \"cats\""]);
        _screen.Finished.Select(s => s.Number).ShouldBe([1, 2, 3]);
        _screen.More.ShouldBe(["press enter", "expect title contains \"cats\""]);
        _screen.Looked.ShouldBe(1);
    }

    [Fact]
    public async Task A_no_to_risky_next_steps_stops_the_test()
    {
        // Pressing Enter can send something, so steps written later that do it are shown first.
        var session = Session(new FakeChatClient(LooksAgain) { LaterReplies = [[TwoSteps]] });
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);
        _screen.Answer = false;

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, true, Ct);

        result.StoppedByTester.ShouldBeTrue();
        _screen.Questions.ShouldHaveSingleItem().ShouldContain("press enter");
    }

    [Fact]
    public async Task A_closed_app_is_not_the_apps_mistake()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(_ => throw new InvalidOperationException("The app is closed."));

        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter"), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("The app is closed.");
        result.Steps.ShouldHaveSingleItem().Result.ShouldBeNull();
    }

    [Fact]
    public async Task A_model_that_fails_partway_is_told_in_plain_words()
    {
        var session = Session(new FakeChatClient(LooksAgain) { FailAfterCalls = 1, LaterFailure = new HttpRequestException("no route") });
        var proposal = await session.WriteStepsAsync("Search for cats", Ct);

        var result = await session.RunAsync(new TestPlan(proposal.Steps, proposal.More, ProposedByVera: true), _screen, true, Ct);

        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBe("Could not reach Ollama. Start it and try again.");
        result.Steps.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_stop_is_the_testers_not_an_error()
    {
        using var stop = new CancellationTokenSource();
        _adapter.When(a => a.PressKeyAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())).Do(_ => stop.Cancel());

        var result = await Session(new FakeChatClient()).RunAsync(Plan("press enter", "press tab"), _screen, true, stop.Token);

        result.StoppedByTester.ShouldBeTrue();
        result.Verdict.ShouldBe(Verdict.Inconclusive);
        result.Problem.ShouldBeNull();
    }

    [Fact]
    public async Task The_next_question_knows_how_the_test_went()
    {
        var client = new FakeChatClient(WrongTitle);
        var session = Session(client);
        var proposal = await session.WriteStepsAsync("Search for dogs", Ct);
        await session.RunAsync(new TestPlan(proposal.Steps, false, ProposedByVera: true), _screen, true, Ct);

        await session.WriteStepsAsync("Try again", Ct);

        client.Calls[^1].ShouldContain(m => m.Text.Contains("check failed"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private TestSession Session(IChatClient client)
    {
        var chat = new ChatSession(client, new LlmProfile { Provider = "Ollama", DisplayName = "Local", Model = "m" }, Substitute.For<IConnectionChecker>(), Substitute.For<IFileReader>());
        var runner = new StepRunner(_ => _adapter, Substitute.For<ILlmClient>(), Substitute.For<ISecretStore>(), _output, TimeSpan.Zero, TimeSpan.Zero);
        return new TestSession(chat, new ChatAppContextReader(_ => _adapter, _apps), runner, new RunningAppInfo(1234, "Shop", "Shop - cats"), Model, []);
    }

    private static TestPlan Plan(params string[] steps) => new([.. steps.Select(s => StepParser.Parse(s)!)], LookAgain: false, ProposedByVera: true);

    private static byte[] Png()
    {
        using var bitmap = new SkiaSharp.SKBitmap(400, 300);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class Screen : ITestScreen
    {
        public List<StepActivity> Activities { get; } = [];

        public List<StepResult> Finished { get; } = [];

        public List<string> More { get; } = [];

        public List<string> Questions { get; } = [];

        public int Looked { get; private set; }

        public bool Answer { get; set; } = true;

        void ITestScreen.Activity(StepActivity activity) => Activities.Add(activity);

        void ITestScreen.Finished(StepResult result) => Finished.Add(result);

        public void LookingAgain() => Looked++;

        public void MoreSteps(IReadOnlyList<StepCommand> steps) => More.AddRange(steps.Select(s => s.ToString()!));

        public Task<bool> AskAsync(string question, CancellationToken ct)
        {
            Questions.Add(question);
            return Task.FromResult(Answer);
        }
    }
}
