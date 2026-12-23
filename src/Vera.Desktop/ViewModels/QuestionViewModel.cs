using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>How a question was answered. <see cref="Stay"/> changes nothing.</summary>
public enum Reply
{
    Yes,
    No,
    Stay,
}

/// <summary>A question over the whole window. Closing it any other way gives the safe answer: stay, else no.</summary>
/// <param name="stay">A third answer that changes nothing; null when there are two.</param>
/// <param name="name">What the name box starts with; null for no name box.</param>
public sealed class QuestionViewModel(string text, string yes, string no, string? stay = null, string? name = null) : ObservableObject
{
    private readonly TaskCompletionSource<Reply> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The box has one line.
    private string _name = name?.ReplaceLineEndings(" ") ?? "";

    public string Text { get; } = text;

    public string Yes { get; } = yes;

    public string No { get; } = no;

    public string? Stay { get; } = stay;

    public bool HasStay => Stay is not null;

    public bool HasName { get; } = name is not null;

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
            {
                YesCommand.Refresh();
            }
        }
    }

    /// <summary>Asked when the question's turn comes: an answer that is known by then, so it isn't shown.</summary>
    internal Func<Reply?>? Known { get; init; }

    public Task<Reply> Answer => _answer.Task;

    public Command YesCommand => field ??= new Command(() => Close(Reply.Yes), () => !HasName || !string.IsNullOrWhiteSpace(Name));

    public Command NoCommand => field ??= new Command(() => Close(Reply.No));

    public Command StayCommand => field ??= new Command(() => Close(Reply.Stay));

    /// <summary>What Esc does.</summary>
    public Command SafeCommand => HasStay ? StayCommand : NoCommand;

    public void Close(Reply reply) => _answer.TrySetResult(reply);

    internal void CloseSafely() => Close(HasStay ? Reply.Stay : Reply.No);
}
