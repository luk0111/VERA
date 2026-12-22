using Vera.Core;
using Vera.Input;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>An "expect … contains" step that waits, in a window read with OCR whose every picture is new: it must not ask the model on each one.</summary>
public sealed class ContainsWaitTests : IDisposable
{
    private const string Expect = "expect the Document contains \"hello 42\"";

    private static readonly ScreenRect Place = new(100, 100, 400, 300);

    // Where the model draws the document, and a line inside it, from the window's corner.
    private static readonly ScreenRect Box = new(0, 40, 400, 200);
    private static readonly ScreenRect Inside = new(10, 60, 80, 16);
    private static readonly ScreenRect Above = new(10, 10, 80, 16);

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-contains-tests", Guid.NewGuid().ToString("N"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task While_the_same_lines_are_read_the_model_is_asked_once()
    {
        var window = Shows(_ => [("File", Above), ("bye", Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldBe("text area \"Document\" has \"bye\", which doesn't contain \"hello 42\".");
        window.Readings.ShouldBeGreaterThan(3);
        window.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task When_the_lines_keep_changing_the_model_is_asked_once_more()
    {
        var window = Shows(reading => [("File", Above), (new string('x', reading), Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Readings.ShouldBeGreaterThan(3);
        window.Questions.ShouldBe(2);
    }

    [Fact]
    public async Task Text_that_appears_in_the_box_later_passes()
    {
        var window = Shows(reading => reading < 3 ? [("File", Above)] : [("File", Above), ("hello 42", Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBeLessThanOrEqualTo(2);
    }

    // As after a clock ticked or a percentage went up: nothing moved, so the box is still right.
    [Fact]
    public async Task A_number_that_changes_asks_nothing()
    {
        var window = Shows(reading => [("File", Above), ($"hello {39 + reading}", Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task After_the_last_question_the_box_is_kept()
    {
        var window = Shows(reading => [("File", Above), (reading < 5 ? new string('x', reading) : "hello 42", Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);

        // In the reading like any box the model drew, so what is typed in it is covered in the saved picture.
        window.Latest!.Elements.ShouldContain(e => e.Role == "Document");
    }

    // Between two pages the window can be empty for a moment.
    [Fact]
    public async Task A_picture_without_any_text_is_waited_for()
    {
        var window = Shows(reading => reading switch
        {
            1 => [("File", Above)],
            2 => [("Edit", Above)],
            3 => [],
            _ => [("File", Above), ("hello 42", Inside)],
        });

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
    }

    // The model answered before, so VERA knows where to look: the text isn't there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_second_question_without_an_answer_keeps_the_box(bool tooSlow)
    {
        var window = new ChangingWindow(
            reading => (Place, [("File", Above), (new string('x', reading), Inside)]),
            (question, _) => question == 1 ? ChangingWindow.Found(Document(Place))
                : tooSlow ? throw new InvalidOperationException("The model took longer than 90 s.") : ChangingWindow.GaveUp);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldStartWith("text area \"Document\" has \"xx");
        window.Questions.ShouldBe(2);
    }

    [Fact]
    public async Task A_first_question_without_an_answer_is_not_a_problem_found()
    {
        var window = new ChangingWindow(_ => (Place, [("File", Above)]), (_, _) => ChangingWindow.GaveUp);

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.NotDone);
        window.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task The_box_moves_with_the_window()
    {
        var window = new ChangingWindow(
            reading => (reading < 3 ? Place : Place with { X = 700, Y = 500 }, [("File", Above), ($"hello {(reading < 4 ? 1 : 42)}", Inside)]),
            (_, _) => ChangingWindow.Found(Document(Place)));

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task A_window_of_another_size_is_asked_about_once_more()
    {
        var window = new ChangingWindow(
            reading => (reading < 3 ? Place : Place with { Width = 500 }, [("File", Above), ("bye", Inside)]),
            (_, screen) => ChangingWindow.Found(Document(screen.Elements[0].Bounds)));

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Questions.ShouldBe(2);
    }

    // The box may be over something else then, and there is no question left to find out.
    [Fact]
    public async Task A_window_whose_size_keeps_changing_is_not_a_problem_found()
    {
        var window = new ChangingWindow(
            reading => (Place with { Width = 400 + (10 * reading) }, [("File", Above), ("bye", Inside)]),
            (_, screen) => ChangingWindow.Found(Document(screen.Elements[0].Bounds)));

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("The window's size changed, so VERA can't tell where \"the Document\" is any more.");
        window.Questions.ShouldBe(2);
    }

    // The model picks a line VERA read: its new text is read there, not asked for.
    [Fact]
    public async Task A_line_is_read_again_where_it_was()
    {
        var window = new ChangingWindow(
            reading => (Place, [("File", Above), ($"Total: {(reading < 3 ? "9" : "1042")} lei", Inside with { Width = reading < 3 ? 80 : 110 })]),
            (_, screen) => ChangingWindow.Found(screen.Elements[2]));

        var step = await RunAsync(window, "expect the total contains \"1042\"");

        step.Outcome.ShouldBe(StepOutcome.Done);
        step.Message.ShouldBe("text \"Total: 1042 lei\" contains \"1042\"");
        step.Found.ShouldNotBeNull().ShouldHaveSingleItem().Element.ShouldNotBeNull().Name.ShouldBe("Total: 1042 lei");
        window.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task Something_that_never_comes_is_asked_about_twice_at_most()
    {
        var window = new ChangingWindow(reading => (Place, [(new string('x', reading), Above)]), (_, _) => ChangingWindow.NotThere);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldStartWith("I can't find \"the Document\" on this screen.");
        window.Readings.ShouldBeGreaterThan(3);
        window.Questions.ShouldBeLessThanOrEqualTo(2);
    }

    // The question that is left isn't spent on "Loading": the page that comes after it would fail the test on its own.
    [Fact]
    public async Task A_page_that_opens_slowly_is_not_a_problem_found()
    {
        var window = new ChangingWindow(
            reading => (Place, reading < 5 ? [("Loading" + new string('.', reading) + new string('x', reading), Above)] : [("File", Above), ("hello 42", Inside)]),
            (_, screen) => screen.Elements.Count > 2 ? ChangingWindow.Found(Document(Place)) : ChangingWindow.NotThere);

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
    }

    // It is on the page now, with other text: that is what the tester reads, not that it is missing.
    [Fact]
    public async Task What_came_with_other_text_is_looked_for_at_the_end()
    {
        var window = new ChangingWindow(
            reading => (Place, reading < 3 ? [("Loading", Above)] : [("File", Above), ("bye", Inside)]),
            (_, screen) => screen.Elements.Count > 2 ? ChangingWindow.Found(Document(Place)) : ChangingWindow.NotThere);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldBe("text area \"Document\" has \"bye\", which doesn't contain \"hello 42\".");
        window.Questions.ShouldBe(2);
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    private static ChangingWindow Shows(Func<int, (string, ScreenRect)[]> lines) =>
        new(reading => (Place, lines(reading)), (_, screen) => ChangingWindow.Found(Document(screen.Elements[0].Bounds)));

    // The box the model draws, on the screen.
    private static UiElement Document(ScreenRect window) =>
        DrawnBoxWindow.Box("Document", "Document", Box with { X = window.X + Box.X, Y = window.Y + Box.Y });

    // Waits 0.5 s, reading every 50 ms.
    private async Task<StepResult> RunAsync(ChangingWindow window, string line)
    {
        var runner = new StepRunner(
            _ => window, Substitute.For<ILlmClient>(), Substitute.For<ISecretStore>(), _output, TimeSpan.Zero, TimeSpan.FromMilliseconds(500), mode: InteractionMode.Vision, textReader: window);
        var result = await runner.RunAsync(1234, "Shop", [StepParser.Parse(line)!], null, null, null, Ct);
        result.StoppedBy.ShouldBeNull();
        return result.Steps.ShouldHaveSingleItem();
    }
}
