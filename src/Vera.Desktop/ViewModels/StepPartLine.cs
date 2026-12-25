using Vera.Application;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>One part of a step, under the step it belongs to: which page, what VERA found, what it did, whether that worked.</summary>
/// <param name="text">What VERA says about it; while it waits and this is empty, <see cref="Text"/> says what comes.</param>
public sealed class StepPartLine(StepPartKind kind, PartState state, string text, string? note = null) : ObservableObject
{
    /// <summary>For a part its step ended before, in the words of a step the test ended before.</summary>
    internal const string NotRun = "Not run";

    private PartState _state = state;
    private string _text = Words(kind, state, text);
    private string? _note = note;

    public StepPartKind Kind { get; } = kind;

    public string Label { get; } = kind switch
    {
        StepPartKind.Page => "Page",
        StepPartKind.Find => "Find",
        StepPartKind.Do => "Do",
        _ => "Check",
    };

    public PartState State => _state;

    public string Text => _text;

    /// <summary><see cref="StepPart.Note"/>, under the text; null when there is none.</summary>
    public string? Note => _note;

    /// <summary>The whole line in words, for a screen reader: the icon says the state only to who sees it.</summary>
    public string Spoken => State == PartState.Waiting && Text == NotRun ? $"{Label}: {Text}" : $"{Label}, {StateInWords}: {Text}{(Note is null ? "" : $". {Note}")}";

    private string StateInWords => State switch
    {
        PartState.Waiting => "waiting",
        PartState.Running => "running",
        PartState.Done => "done",
        PartState.NotSure => "not sure",
        _ => "failed",
    };

    /// <summary>Says how far the part is now. Only what changed is drawn again.</summary>
    internal void Become(PartState state, string text, string? note = null)
    {
        if (Set(ref _state, state, nameof(State)) | Set(ref _text, Words(Kind, state, text), nameof(Text)) | Set(ref _note, note, nameof(Note)))
        {
            Raise(nameof(Spoken));
        }
    }

    private static string Words(StepPartKind kind, PartState state, string text) =>
        state == PartState.Waiting && text.Length == 0 ? kind switch
        {
            StepPartKind.Page => "Which page is open?",
            StepPartKind.Find => "Where is it?",
            StepPartKind.Do => "Not done yet",
            _ => "Did it work?",
        }

        // A site, a window's title and an element keep their own first letter; the rest are sentences.
        : text.Length == 0 || kind == StepPartKind.Page || (kind == StepPartKind.Find && state == PartState.Done) ? text
        : char.ToUpperInvariant(text[0]) + text[1..];
}
