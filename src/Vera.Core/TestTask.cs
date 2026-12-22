namespace Vera.Core;

/// <summary>One test, written by the tester in plain language.</summary>
/// <param name="Description">What to do, e.g. <c>Log in with the wrong password</c>.</param>
/// <param name="ExpectedResult">What must happen, e.g. <c>An error message is shown</c>.</param>
/// <param name="Goal">What the test is for, in the tester's words. It is sent to the model as data, not as an instruction; null sends nothing.</param>
public sealed record TestTask(string Description, string ExpectedResult, AppTarget Target, string? Goal = null);