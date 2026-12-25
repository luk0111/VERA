namespace Vera.Core;

public enum AgentActionType
{
    /// <summary>Click <see cref="AgentAction.Target"/>.</summary>
    Click,

    /// <summary>Type <see cref="AgentAction.Text"/> into <see cref="AgentAction.Target"/>. May contain <c>{{secret:name}}</c>.</summary>
    Type,

    /// <summary>Press the keys in <see cref="AgentAction.Text"/>, e.g. <c>Enter</c> or <c>Ctrl+S</c>.</summary>
    PressKey,

    /// <summary>Wait for the app, e.g. while it loads.</summary>
    Wait,

    /// <summary>The test is over and the expected result was seen: the verdict is Passed.</summary>
    Done,

    /// <summary>The test is over and the expected result was not seen: the verdict is Failed.</summary>
    Fail,

    /// <summary>Double-click <see cref="AgentAction.Target"/>.</summary>
    DoubleClick,

    /// <summary>Right-click <see cref="AgentAction.Target"/>, e.g. for its context menu.</summary>
    RightClick,

    /// <summary>Rest the pointer on <see cref="AgentAction.Target"/>.</summary>
    Hover,

    /// <summary>Scroll over <see cref="AgentAction.Target"/> by <see cref="AgentAction.DeltaY"/> and <see cref="AgentAction.DeltaX"/> wheel notches.</summary>
    Scroll,

    /// <summary>Drag <see cref="AgentAction.Target"/> and drop it on <see cref="AgentAction.To"/>.</summary>
    Drag,

    /// <summary>The task can't be done, e.g. the app is stuck: the verdict is Inconclusive, not a wrong Fail.</summary>
    GiveUp,
}

/// <summary>The one action the model chose for this step.</summary>
/// <param name="Target">What to act on: a numbered element, or a point in the screenshot's pixels. Null for actions that need none.</param>
/// <param name="Text">The text to type, or the keys to press.</param>
/// <param name="Reason">Why the model chose it, in one sentence. Shown to the tester and logged.</param>
/// <param name="To">Where a <see cref="AgentActionType.Drag"/> drops.</param>
/// <param name="DeltaY">For <see cref="AgentActionType.Scroll"/>: wheel notches, positive is down.</param>
/// <param name="DeltaX">For <see cref="AgentActionType.Scroll"/>: wheel notches, positive is right.</param>
public sealed record AgentAction(
    AgentActionType Type,
    ActionTarget? Target,
    string? Text,
    string Reason,
    ActionTarget? To = null,
    int DeltaY = 0,
    int DeltaX = 0)
{
    /// <summary>The places the model compared before it chose <see cref="Target"/>; null when it wasn't asked to, or its comparison can't be read.</summary>
    public ComparedPlaces? Compared { get; init; }
}
