namespace Vera.Core;

/// <summary>One test, written by the tester in plain language.</summary>
/// <param name="Description">What to do, e.g. <c>Log in with the wrong password</c>.</param>
/// <param name="ExpectedResult">What must happen, e.g. <c>An error message is shown</c>.</param>
/// <param name="Goal">What the test is for, in the tester's words. It is sent to the model as data, not as an instruction; null sends nothing.</param>
public sealed record TestTask(string Description, string ExpectedResult, AppTarget Target, string? Goal = null)
{
    /// <summary>What will be typed into the element the task is about, with names instead of secrets. Data, like <see cref="Goal"/>.</summary>
    public string? Typing { get; init; }

    /// <summary>What the test does right after it. Data, like <see cref="Goal"/>.</summary>
    public string? Next { get; init; }

    /// <summary>Whether the model first compares the places that could be meant (<see cref="AgentAction.Compared"/>).</summary>
    public bool Compare { get; init; }

    /// <summary>Whether the model takes more time to think: the first answer didn't fit, or it wasn't sure.</summary>
    public bool Careful { get; init; }
}
