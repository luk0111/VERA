namespace Vera.Application;

/// <summary>What a part of a step is about.</summary>
public enum StepPartKind
{
    /// <summary>Which site or window is open.</summary>
    Page,

    /// <summary>The element the step is about.</summary>
    Find,

    /// <summary>The click, typing, key, scroll, drag or hover.</summary>
    Do,

    /// <summary>Whether an action had an effect, or what an <c>expect</c> step checks.</summary>
    Check,
}

/// <summary>How far a part of a step is.</summary>
public enum PartState
{
    Waiting,
    Running,
    Done,

    /// <summary>VERA can't tell. It never stops the test.</summary>
    NotSure,

    Failed,
}

/// <summary>One part of a step, as the tester sees it under the step.</summary>
/// <param name="Text">A few words, e.g. <c>button "Search"</c>; empty while it waits. Never typed text, what a field holds or a full address.</param>
public sealed record StepPart(StepPartKind Kind, PartState State, string Text)
{
    /// <summary>
    /// Under Find: the other place the step could have meant, and what it would have done. In the model's words, which can repeat text from the screen,
    /// so it is only shown and never saved. Null when there was no other place.
    /// </summary>
    public string? Note { get; init; }

    /// <summary>The parts of a step, in the order they happen.</summary>
    public static IReadOnlyList<StepPartKind> KindsOf(StepCommand step) => step switch
    {
        ScrollStep scroll when ElementFinder.MeansWindow(scroll.Target) => [StepPartKind.Page, StepPartKind.Do, StepPartKind.Check],
        PressStep => [StepPartKind.Page, StepPartKind.Do, StepPartKind.Check],
        HoverStep => [StepPartKind.Page, StepPartKind.Find, StepPartKind.Do],
        ExpectShownStep or ExpectGoneStep or ExpectContainsStep => [StepPartKind.Page, StepPartKind.Find, StepPartKind.Check],
        ExpectTitleStep => [StepPartKind.Page, StepPartKind.Check],
        _ => [StepPartKind.Page, StepPartKind.Find, StepPartKind.Do, StepPartKind.Check],
    };

    /// <summary>What the step is doing in the app, while it does it.</summary>
    internal static string Doing(StepCommand step) => step switch
    {
        ClickStep => "Clicking…",
        RightClickStep => "Right-clicking…",
        DoubleClickStep => "Double-clicking…",
        TypeStep => "Typing…",
        PressStep press => $"Pressing {press.Keys}…",
        ScrollStep or ScrollUntilStep => "Scrolling…",
        DragStep => "Dragging…",
        HoverStep => "Hovering…",
        _ => "",
    };

    /// <summary>What the step did in the app, or what its check found true.</summary>
    internal static string Did(StepCommand step) => step switch
    {
        ClickStep => "clicked",
        RightClickStep => "right-clicked",
        DoubleClickStep => "double-clicked",
        TypeStep => "typed",
        PressStep press => $"pressed {press.Keys}",
        ScrollStep scroll => $"scrolled {scroll.Direction.ToString().ToLowerInvariant()}",
        ScrollUntilStep until => $"scrolled {until.Direction.ToString().ToLowerInvariant()}",
        DragStep => "dragged",
        HoverStep => "hovered",
        ExpectShownStep => "It is shown",
        ExpectGoneStep => "It is gone",
        ExpectContainsStep => "The text is there",
        ExpectTitleStep => "The title is right",
        _ => "",
    };
}
