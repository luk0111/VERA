namespace Vera.Llm.Sensitive;

/// <summary>
/// The sensitive content check is on but can't read the screenshot's text, so the picture isn't sent.
/// An <see cref="InvalidOperationException"/>, so the step runner and <c>/preview</c> show its message like other errors.
/// </summary>
public sealed class SensitiveCheckUnavailableException : InvalidOperationException
{
    public SensitiveCheckUnavailableException(string reason, Exception? inner = null)
        : base($"The sensitive content check is on, but this computer can't read text in the screenshot: {reason}", inner)
    {
    }
}
