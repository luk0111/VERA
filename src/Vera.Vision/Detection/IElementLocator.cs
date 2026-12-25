using Vera.Core;

namespace Vera.Vision.Detection;

/// <summary>How careful a lookup must be about what it finds.</summary>
public enum LocateCare
{
    /// <summary>The step acts on the element: pick the best match.</summary>
    Act,

    /// <summary>The step checks that the element is there: only an element that really matches counts.</summary>
    MustMatch,

    /// <summary>The step checks that the element is gone: only say it is not there when it truly is not.</summary>
    MustBeGone,
}

/// <summary>A line of text read from the picture that might be the element, marked with a number.</summary>
/// <param name="Number">The number drawn next to it on the picture.</param>
/// <param name="Text">The text that was read.</param>
/// <param name="Bounds">Where it is, in pixels of the picture.</param>
public sealed record LocateCandidate(int Number, string Text, ScreenRect Bounds);

/// <summary>What VERA can say about an element it looks for, beyond the tester's words for it.</summary>
/// <param name="Advice">What VERA will do with it and what it looks like, one sentence per line. An instruction to the model, so only VERA's own words.</param>
/// <param name="Goal">What the whole test is for, in the tester's words, with typed secrets already hidden. Data, never an instruction.</param>
public sealed record LocateHint(string Advice, string? Goal = null)
{
    /// <summary>What VERA will type into it, with names instead of secrets; null for a click. Data, never an instruction.</summary>
    public string? Typing { get; init; }

    /// <summary>What the test does right after this step. Data, never an instruction.</summary>
    public string? Next { get; init; }

    /// <summary>Whether the model takes more time to think: the first answer didn't fit, or it wasn't sure.</summary>
    public bool Careful { get; init; }
}

/// <summary>The question "where is this element?" about one picture.</summary>
/// <param name="ScreenshotPng">The picture, without marks.</param>
/// <param name="WindowTitle">The title of the window it shows.</param>
/// <param name="What">The element in the tester's words, e.g. "the Save button".</param>
/// <param name="Care">How careful the answer must be.</param>
/// <param name="Candidates">The marked lines of text that might be it. Empty when none matched.</param>
/// <param name="WantsField">True when the tester means the field next to a label, not the label itself.</param>
/// <param name="Shown">
/// Everything the reading found on the picture, with its text and its box in the picture's pixels. Never sent to the model: it is there so a wrapper can
/// paint over what must not be seen, e.g. a typed secret the app shows on a line. Null when unknown.
/// </param>
/// <param name="Hint">What more VERA can say about the element; null says nothing.</param>
public sealed record LocateQuestion(
    ReadOnlyMemory<byte> ScreenshotPng,
    string WindowTitle,
    string What,
    LocateCare Care,
    IReadOnlyList<LocateCandidate> Candidates,
    bool WantsField,
    IReadOnlyList<LocateCandidate>? Shown = null,
    LocateHint? Hint = null);

/// <summary>What the model answered to a <see cref="LocateQuestion"/>.</summary>
/// <param name="Reason">Why, in the model's words.</param>
public abstract record LocateAnswer(string Reason)
{
    /// <summary>The places the model compared before it answered; null when it wasn't asked to, or its comparison can't be read.</summary>
    public ComparedPlaces? Compared { get; init; }
}

/// <summary>It is one of the marked candidates.</summary>
public sealed record Picked(int Number, string Reason) : LocateAnswer(Reason);

/// <summary>It is a box the model drew itself.</summary>
/// <param name="Element">The element, with its box in pixels of the picture.</param>
public sealed record Boxed(DetectedElement Element, string Reason) : LocateAnswer(Reason);

/// <summary>The element is not on the picture.</summary>
public sealed record NotThere(string Reason) : LocateAnswer(Reason);

/// <summary>The model could not tell.</summary>
public sealed record GaveUp(string Reason) : LocateAnswer(Reason);

/// <summary>Finds one element on a picture by asking "where is X?".</summary>
public interface IElementLocator
{
    /// <summary>Answers the question about the picture.</summary>
    Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct);
}
