using Vera.Core;
using Vera.Input;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

/// <summary>An "expect … contains" step that waits, in a window read with OCR whose every picture is new: it must not ask the model on each one.</summary>
public sealed class ContainsWaitTests : IDisposable
{
    private const string Expect = "expect the Document contains \"hello 42\"";
    private const string ExpectTotal = "expect the total contains \"42\"";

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

        // In the last reading like any box the model drew, so what is typed in it is covered in the saved picture.
        window.Latest!.Elements.ShouldContain(e => e.Role == "Document");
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

    // A percentage went up: the old box says when to ask, and only the answer about this reading passes.
    [Fact]
    public async Task A_number_that_becomes_the_text_is_asked_about_once()
    {
        var window = Shows(reading => [("File", Above), ($"hello {39 + reading}", Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
    }

    [Fact]
    public async Task A_box_of_an_older_page_is_asked_about_when_the_text_appears()
    {
        var window = Shows(reading => [("File", Above), (reading < 5 ? new string('x', reading) : "hello 42", Inside)]);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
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

    // The box is of an older page, so what is in it now says nothing about the document.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_last_question_without_an_answer_is_not_a_problem_found(bool tooSlow)
    {
        var window = new ChangingWindow(
            reading => (Place, [("File", Above), (new string('x', reading), Inside)]),
            (question, _) => question == 1 ? ChangingWindow.Found(Document(Place))
                : tooSlow ? throw new InvalidOperationException("The model took longer than 90 s.") : ChangingWindow.GaveUp);

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe($"VERA can't tell where \"the Document\" is on the page as it is now. {(tooSlow ? "The model took longer than 90 s." : "The AI gave up: Too blurry.")}");
        step.Found.ShouldNotBeNull().ShouldHaveSingleItem().Element.ShouldBeNull();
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
            (_, screen) => ChangingWindow.Found(Document(screen.Elements[0].Bounds)));

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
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

    [Fact]
    public async Task A_window_whose_size_keeps_changing_is_asked_about_at_the_end()
    {
        var window = new ChangingWindow(
            reading => (Place with { Width = 400 + (10 * reading) }, [("File", Above), ("bye", Inside)]),
            (_, screen) => ChangingWindow.Found(Document(screen.Elements[0].Bounds)));

        var step = await RunAsync(window, Expect);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldBe("text area \"Document\" has \"bye\", which doesn't contain \"hello 42\".");
        window.Questions.ShouldBe(2);
    }

    // The model picks a line VERA read: its new text is read there, and asked about once it is the one looked for.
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
        window.Questions.ShouldBe(2);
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

    // A to E: the model is always right, or says it can't tell. It picks the line, or draws a box around it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_text_on_the_page_after_a_loading_one_passes(bool draws)
    {
        var window = Totals(draws, reading => reading switch
        {
            < 3 => [("Cart", Row(0)), ("Total: 9", Row(1))],
            < 5 => [("Loading", Row(0))],
            _ => [("Order", Row(0)), ("Thank you", Row(1)), ("Total: 42", Row(4))],
        });

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_text_of_something_else_at_the_old_place_fails(bool draws)
    {
        var window = Totals(draws, reading => reading switch
        {
            1 => [("Cart", Row(0)), ("Total: 9", Row(2))],
            < 4 => [("Cart", Row(0)), ("Shipping: 42", Row(1)), ("Total: 9", Row(2))],
            _ => [("Cart", Row(0)), ("Voucher", Row(1)), ("Shipping: 42", Row(2)), ("Total: 9", Row(3))],
        });

        var step = await RunAsync(window, ExpectTotal);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldContain("has \"Total: 9\", which doesn't contain \"42\".");
        window.Questions.ShouldBe(3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_text_at_the_old_place_is_not_enough_when_the_model_cant_tell(bool draws)
    {
        var window = Totals(
            draws,
            reading => reading < 3 ? [("Cart", Row(0)), ("Total: 9", Row(1))] : [("Order", Row(0)), ("Total: 42", Row(1))],
            question => question > 1);

        var step = await RunAsync(window, ExpectTotal);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA can't tell where \"the total\" is on the page as it is now. The AI gave up: Too blurry.");
        window.Questions.ShouldBe(3);
    }

    // The same words, a row lower: the subtotal is now where the total was.
    [Theory]
    [InlineData(false, 9, StepOutcome.CheckFailed)]
    [InlineData(true, 9, StepOutcome.CheckFailed)]
    [InlineData(false, 42, StepOutcome.Done)]
    [InlineData(true, 42, StepOutcome.Done)]
    public async Task Lines_that_moved_a_row_are_asked_about(bool draws, int total, StepOutcome outcome)
    {
        var window = Totals(draws, reading => reading < 3
            ? [("Subtotal: 9", Row(1)), ("Total: 9", Row(2))]
            : [($"Subtotal: {(total == 9 ? 42 : 9)}", Row(2)), ($"Total: {total}", Row(3))]);

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(outcome);
        window.Questions.ShouldBe(2);
    }

    // Numbers don't count for the same page, so another row's 42 can come to where the row was that the model picked.
    [Theory]
    [MemberData(nameof(MovedNumbers))]
    public async Task Another_number_at_the_old_place_fails(string how, (string, ScreenRect)[] before, int then, (string, ScreenRect)[] after, int now, bool draws)
    {
        var window = Picks(draws, reading => reading < 3 ? (before, then) : (after, now));

        var step = await RunAsync(window, "expect the quantity contains \"42\"");

        step.Outcome.ShouldBe(StepOutcome.CheckFailed, how);
        step.Message.ShouldContain($"has \"{after[now].Item1}\", which doesn't contain \"42\".");
        window.Questions.ShouldBe(2);
    }

    public static TheoryData<string, (string, ScreenRect)[], int, (string, ScreenRect)[], int, bool> MovedNumbers()
    {
        static (string, ScreenRect)[] Rows(params string[] texts) => [.. texts.Select((t, i) => (t, Row(i)))];
        static (string, ScreenRect)[] Cells(params string[] texts) => [.. texts.Select((t, i) => (t, new ScreenRect(10 + (60 * i), 40, 20, 16)))];

        var data = new TheoryData<string, (string, ScreenRect)[], int, (string, ScreenRect)[], int, bool>();
        foreach (var draws in new[] { false, true })
        {
            data.Add("orders scrolled", Rows("Order 40", "Order 41", "Order 42", "Order 43"), 1, Rows("Order 41", "Order 42", "Order 43", "Order 44"), 0, draws);
            data.Add("quantities scrolled", Rows("Qty: 1", "Qty: 1", "Qty: 1", "Qty: 42"), 2, Rows("Qty: 1", "Qty: 1", "Qty: 42", "Qty: 5"), 1, draws);
            data.Add("two rows scrolled", Rows("Qty: 9", "Qty: 5"), 0, Rows("Qty: 42", "Qty: 9"), 1, draws);
            data.Add("two rows sorted", Rows("Qty: 9", "Qty: 42"), 0, Rows("Qty: 42", "Qty: 9"), 1, draws);
            data.Add("42 scrolls in", Rows("Qty: 1", "Qty: 1", "Qty: 1"), 2, Rows("Qty: 1", "Qty: 1", "Qty: 42"), 1, draws);
            data.Add("cells scrolled sideways", Cells("7", "9", "42"), 1, Cells("9", "42", "5"), 0, draws);
        }

        return data;
    }

    // Each time the 42 is where the quantity was. After the third question the wait goes on without the model.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task After_three_questions_only_the_page_of_the_last_answer_fails(bool draws, bool changesAgain)
    {
        var window = Picks(draws, reading => reading is 1 or 3 || (reading > 3 && !changesAgain)
            ? ([("Qty: 9", Row(0)), ("Qty: 42", Row(1))], 0)
            : ([("Qty: 42", Row(0)), ("Qty: 9", Row(1))], 1));

        var step = await RunAsync(window, "expect the quantity contains \"42\"");

        window.Readings.ShouldBeGreaterThan(4);
        window.Questions.ShouldBe(3);
        if (!changesAgain)
        {
            step.Outcome.ShouldBe(StepOutcome.CheckFailed);
            step.Message.ShouldContain("has \"Qty: 9\", which doesn't contain \"42\".");
            return;
        }

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA can't tell where \"the quantity\" is on the page as it is now. It asked the AI 3 times, and then the page changed again.");
        step.Found.ShouldNotBeNull().ShouldHaveSingleItem().Element.ShouldBeNull();
    }

    // An empty field: its cursor is all there is to read, or nothing while it blinks.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_window_with_only_a_cursor_is_waited_for(bool blinks)
    {
        var window = Shows(reading => reading > 4 ? [("hello 42", Inside)] : blinks && reading % 2 == 0 ? [] : [("|", Inside with { Width = 2 })]);

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
    }

    [Fact]
    public async Task A_window_with_only_a_cursor_doesnt_have_the_text()
    {
        var window = Shows(_ => [("|", Inside with { Width = 2 })]);

        (await RunAsync(window, Expect)).Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Questions.ShouldBe(1);
    }

    // The clock gets wider at 10:00, and the cursor is read as a line of its own or at the end of one.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_clock_and_a_cursor_ask_nothing(bool draws)
    {
        var window = Totals(draws, reading =>
        [
            ($"{(reading < 4 ? 9 : 10)}:{reading:00}", reading < 4 ? new ScreenRect(350, 10, 30, 16) : new ScreenRect(340, 10, 40, 16)),
            (reading % 2 == 0 ? "Total: 9" : "Total: 9|", Row(1)),
            .. reading % 3 == 0 ? new[] { ("|", Row(3) with { Width = 2 }) } : [],
        ]);

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Readings.ShouldBeGreaterThan(3);
        window.Questions.ShouldBe(1);
    }

    // On both sides of any grid, and the row above gets no nearer than its own place: its text isn't the total's.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_few_pixels_ask_nothing(bool draws)
    {
        var window = Totals(draws, reading =>
        {
            var off = (reading % 3) - 1;
            return
            [
                ("Subtotal: 42", new ScreenRect(10 + (3 * off), 40 - (3 * off), 100 - (2 * off), 16 + off)),
                ("Total: 9", new ScreenRect(10 - (3 * off), 60 + (3 * off), 80 + (2 * off), 16 - off)),
            ];
        });

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Readings.ShouldBeGreaterThan(3);
        window.Questions.ShouldBe(1);
    }

    // The box holds the lines it held when the model drew it, also when one moves a little over its edge or gets wider with its number.
    [Fact]
    public async Task A_line_next_to_the_box_that_moves_into_it_a_little_is_not_in_it()
    {
        var window = new ChangingWindow(
            reading => (Place, [("Subtotal: 42", new ScreenRect(10, reading == 1 ? 40 : 43, 100, 16)), ("Total: 9", Row(3))]),
            (_, _) => ChangingWindow.Found(OnScreen("Edit", "Total", new ScreenRect(0, 50, 200, 40))));

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Questions.ShouldBe(1);
    }

    [Fact]
    public async Task A_number_that_grows_out_of_its_box_is_still_in_it()
    {
        var window = new ChangingWindow(
            reading => (Place, [("Total", Row(1)), (reading < 3 ? "9" : "1000042", new ScreenRect(200, 60, reading < 3 ? 10 : 70, 16))]),
            (question, _) => ChangingWindow.Found(OnScreen("Edit", "Total", new ScreenRect(195, 55, question == 1 ? 20 : 80, 26))));

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.Done);
        window.Questions.ShouldBe(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whatever_changes_there_are_at_most_three_questions(bool findsIt)
    {
        var window = new ChangingWindow(
            reading => (Place with { Width = 400 + reading }, [(new string('x', reading), Row(reading % 4)), ("Other: 42", Row(4 + (reading % 3)))]),
            (question, screen) => question % 2 == 0 ? ChangingWindow.GaveUp
                : findsIt ? ChangingWindow.Found(screen.Elements[1]) : ChangingWindow.NotThere);

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.CheckFailed);
        window.Readings.ShouldBeGreaterThan(3);
        window.Questions.ShouldBe(3);
    }

    // It was found, then it went away: the message gives the last answer's reason, not "Found it".
    [Fact]
    public async Task What_went_away_is_not_said_to_be_found()
    {
        var window = Totals(draws: false, reading => reading < 3 ? [("Cart", Row(0)), ("Total: 9", Row(1))] : [("Cart", Row(0)), ("Your cart is empty", Row(3))]);

        var step = await RunAsync(window, ExpectTotal);

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        step.Message.ShouldBe("I can't find \"the total\" on this screen. Not there.");
        window.Questions.ShouldBe(2);
    }

    // The message can't say "I can't find it" with the reason of the time it was found.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_the_model_cant_tell_any_more_is_not_said_to_be_missing(bool draws)
    {
        var window = Totals(draws, reading => reading < 3 ? [("Cart", Row(0)), ("Total: 9", Row(1))] : [("Loading", Row(4))], question => question > 1);

        var step = await RunAsync(window, ExpectTotal);

        step.Outcome.ShouldBe(StepOutcome.NotDone);
        step.Message.ShouldBe("VERA can't tell where \"the total\" is on the page as it is now. The AI gave up: Too blurry.");
        window.Questions.ShouldBe(2);
    }

    [Fact]
    public async Task Text_that_is_there_from_the_start_asks_once_and_waits_for_nothing()
    {
        var window = Totals(draws: true, _ => [("Total: 42", Row(1))]);

        (await RunAsync(window, ExpectTotal)).Outcome.ShouldBe(StepOutcome.Done);
        window.Readings.ShouldBe(1);
        window.Questions.ShouldBe(1);
    }

    // The first run found the total with the model. The replay waits for that line without it, also on a page with other lines, and fails without it.
    [Theory]
    [InlineData("Total: 42", StepOutcome.Done)]
    [InlineData("Total: 9", StepOutcome.CheckFailed)]
    public async Task A_replay_asks_nothing(string total, StepOutcome outcome)
    {
        var first = await RunnerFor(Totals(draws: false, _ => [("Cart", Row(0)), ("Total: 42", Row(1))]))
            .RunAsync(1234, "Shop", [StepParser.Parse(ExpectTotal)!], null, null, null, Ct);
        var window = Totals(draws: false, reading => reading < 3 ? [("Loading", Row(0))] : [("Cart 2", Row(0)), ("New", Row(1)), (total, Row(2))]);

        var source = ReplaySource.Load(first.Folder);
        var replay = await RunnerFor(window).RunAsync(1234, "Shop", source.Steps, null, null, null, Ct, replay: source);

        replay.Steps.ShouldHaveSingleItem().Outcome.ShouldBe(outcome);
        window.Questions.ShouldBe(0);
    }

    // Remembered from a run that passed: used while that line is there, and the model is asked once it isn't.
    [Fact]
    public async Task A_remembered_line_asks_nothing_until_it_goes_away()
    {
        async Task<StepOutcome> CheckAsync(ChangingWindow window, string text) =>
            (await RunnerFor(window, Path.Combine(_output, "memory")).RunAsync(
                1234, "Shop - cats", [StepParser.Parse($"expect the total contains \"{text}\"")!], null, null, null, Ct, appName: "Shop")).Steps.ShouldHaveSingleItem().Outcome;

        (await CheckAsync(Totals(draws: false, _ => [("Total: 42", Row(1))]), "42")).ShouldBe(StepOutcome.Done);
        var stays = Totals(draws: false, _ => [("Total: 42", Row(3))]);
        var changes = Totals(draws: false, reading => [($"Total: {(reading < 3 ? 42 : 50)}", Row(3))]);

        (await CheckAsync(stays, "50")).ShouldBe(StepOutcome.CheckFailed);
        (await CheckAsync(changes, "50")).ShouldBe(StepOutcome.Done);

        stays.Questions.ShouldBe(0);
        changes.Questions.ShouldBe(1);
    }

    // Another page came in between, with the line remembered from the first run. What run.json says is of the answer that gave the line.
    [Fact]
    public async Task What_is_recorded_is_of_the_answer_that_found_it()
    {
        var memory = Path.Combine(_output, "memory");
        async Task<StepResult> CheckAsync(ChangingWindow window, string text) =>
            (await RunnerFor(window, memory).RunAsync(
                1234, "Shop - cats", [StepParser.Parse($"expect the total contains \"{text}\"")!], null, null, null, Ct, appName: "Shop")).Steps.ShouldHaveSingleItem();

        (await CheckAsync(Totals(draws: false, _ => [("Total: 42", Row(1))]), "42")).Outcome.ShouldBe(StepOutcome.Done);
        var step = await CheckAsync(Totals(draws: false, reading => reading == 2 ? [("Order", Row(0)), ("Total: 42", Row(4))] : [("Total: 9", Row(1))]), "50");

        step.Outcome.ShouldBe(StepOutcome.CheckFailed);
        var found = step.Found.ShouldNotBeNull().ShouldHaveSingleItem();
        found.Element.ShouldNotBeNull().Name.ShouldBe("Total: 9");
        (found.Reason, found.FromMemory).ShouldBe(("Found it", false));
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

    // Rows of 20 pixels, the text 16 high.
    private static ScreenRect Row(int row) => new(10, 40 + (20 * row), 80, 16);

    // A page with a total, and a model that always knows which line it is, or gives up when asked.
    private static ChangingWindow Totals(bool draws, Func<int, (string, ScreenRect)[]> lines, Func<int, bool>? givesUp = null) =>
        new(reading => (Place, lines(reading)), (question, screen) =>
            givesUp?.Invoke(question) == true ? ChangingWindow.GaveUp
            : screen.Elements.FirstOrDefault(e => e.Name.StartsWith("Total", StringComparison.Ordinal)) is not { } line ? ChangingWindow.NotThere
            : ChangingWindow.Found(draws ? BoxAround(line) : line));

    // A model that always knows which line it is, by its number among the lines, also when lines differ only in their numbers.
    private static ChangingWindow Picks(bool draws, Func<int, ((string, ScreenRect)[] Lines, int Picked)> read)
    {
        var picked = 0;
        return new(
            reading =>
            {
                (var lines, picked) = read(reading);
                return (Place, lines);
            },
            (_, screen) => ChangingWindow.Found(draws ? BoxAround(screen.Elements[picked + 1]) : screen.Elements[picked + 1]));
    }

    private static UiElement BoxAround(UiElement line) =>
        DrawnBoxWindow.Box("Edit", "Total", new ScreenRect(line.Bounds.X - 4, line.Bounds.Y - 2, line.Bounds.Width + 8, line.Bounds.Height + 4));

    private static UiElement OnScreen(string role, string name, ScreenRect box) =>
        DrawnBoxWindow.Box(role, name, box with { X = Place.X + box.X, Y = Place.Y + box.Y });

    // The box the model draws, on the screen.
    private static UiElement Document(ScreenRect window) =>
        DrawnBoxWindow.Box("Document", "Document", Box with { X = window.X + Box.X, Y = window.Y + Box.Y });

    // Waits 0.5 s, reading every 50 ms.
    private async Task<StepResult> RunAsync(ChangingWindow window, string line)
    {
        var result = await RunnerFor(window).RunAsync(1234, "Shop", [StepParser.Parse(line)!], null, null, null, Ct);
        result.StoppedBy.ShouldBeNull();
        return result.Steps.ShouldHaveSingleItem();
    }

    private StepRunner RunnerFor(ChangingWindow window, string? memory = null) => new(
        _ => window, Substitute.For<ILlmClient>(), Substitute.For<ISecretStore>(), _output, TimeSpan.Zero, TimeSpan.FromMilliseconds(500), mode: InteractionMode.Vision, textReader: window, memoryDirectory: memory);
}
