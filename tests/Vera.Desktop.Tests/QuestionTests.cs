using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

/// <summary>The questions over the window: one at a time, some with a third answer or a name.</summary>
public sealed class QuestionTests : IDisposable
{
    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    public QuestionTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Fact]
    public async Task A_second_question_waits_for_the_first()
    {
        var first = _app.AskAsync("One?", ct: TestContext.Current.CancellationToken);
        var second = _app.AskAsync("Two?", ct: TestContext.Current.CancellationToken);
        _app.Question!.Text.ShouldBe("One?");
        _app.Question.Close(Reply.Yes);
        (await first).ShouldBeTrue();
        await FlowTests.Until(() => _app.Question?.Text == "Two?");
        _app.Question!.Close(Reply.No);
        (await second).ShouldBeFalse();
        _app.HasQuestion.ShouldBeFalse();
    }

    [Fact]
    public async Task A_question_nobody_needs_any_more_is_never_shown()
    {
        using var gone = new CancellationTokenSource();
        var first = _app.AskAsync("One?", ct: TestContext.Current.CancellationToken);
        var second = _app.AskAsync("Two?", ct: gone.Token);
        var shown = new List<string>();
        _app.PropertyChanged += (_, _) => shown.Add(_app.Question?.Text ?? "");

        await gone.CancelAsync();
        (await second).ShouldBeFalse();
        _app.Question!.Text.ShouldBe("One?");
        _app.Question.Close(Reply.Yes);
        (await first).ShouldBeTrue();

        _app.HasQuestion.ShouldBeFalse();
        shown.ShouldNotContain("Two?");
    }

    [Theory]
    [InlineData("Stay here", Reply.Stay)]
    [InlineData(null, Reply.No)]
    public async Task A_question_taken_away_gives_the_safe_answer(string? stay, Reply safe)
    {
        using var gone = new CancellationTokenSource();
        var answer = _app.AskAsync(new QuestionViewModel("Leave?", "Save", "Don't save", stay), gone.Token);

        await gone.CancelAsync();

        (await answer).ShouldBe(safe);
        await FlowTests.Until(() => !_app.HasQuestion);
    }

    [Fact]
    public void A_blank_name_cant_be_saved()
    {
        var question = new QuestionViewModel("Save it?", "Save", "Don't save", "Stay here", name: "Rectangle");

        question.Name = "  ";
        question.YesCommand.CanExecute().ShouldBeFalse();
        question.Name = "x";
        question.YesCommand.CanExecute().ShouldBeTrue();
    }

    [Fact]
    public void A_name_with_line_breaks_goes_into_the_box_as_one_line() =>
        new QuestionViewModel("Save it?", "Save", "Don't save", name: "Open Word\r\nand draw\na box").Name.ShouldBe("Open Word and draw a box");
}
