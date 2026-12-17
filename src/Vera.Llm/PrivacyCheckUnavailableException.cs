namespace Vera.Llm;

/// <summary>Private text must be covered, but the picture's text can't be read on this computer: the picture is not sent (#31).</summary>
public sealed class PrivacyCheckUnavailableException : InvalidOperationException
{
    public PrivacyCheckUnavailableException(string reason, Exception? inner = null)
        : base($"VERA couldn't read the text on the screen, so the picture was not sent to the AI model: {reason}", inner)
    {
    }
}
