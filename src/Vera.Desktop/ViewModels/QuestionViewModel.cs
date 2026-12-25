namespace Vera.Desktop.ViewModels;

/// <summary>A yes or no question over the whole window. Closing it any other way is a no.</summary>
/// <param name="yes">Null when there is nothing to choose, only something to read.</param>
public sealed class QuestionViewModel(string text, string? yes, string no)
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string Text { get; } = text;

    public string? Yes { get; } = yes;

    public string No { get; } = no;

    public Task<bool> Answer => _answer.Task;

    public Command YesCommand => field ??= new Command(() => Close(true));

    public Command NoCommand => field ??= new Command(() => Close(false));

    public void Close(bool answer) => _answer.TrySetResult(answer);
}
