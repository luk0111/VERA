namespace Vera.Core;

/// <summary>
/// One action could not be done, e.g. its element isn't on the screen any more: that step failed, and the run can go on.
/// Unlike <see cref="InvalidOperationException"/> from an adapter, which means the app is gone or can't be used and the run stops.
/// </summary>
public sealed class ActionFailedException : Exception
{
    public ActionFailedException()
    {
    }

    public ActionFailedException(string message)
        : base(message)
    {
    }

    public ActionFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
