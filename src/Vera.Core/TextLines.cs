namespace Vera.Core;

/// <summary>
/// Lines of text VERA read off the screen (see <see cref="ITextReader"/>) that join the numbered list after the buttons and fields,
/// so Gemini can point at them in checks. They have no box drawn on the picture, and the Windows and Mac adapters can't act on them.
/// </summary>
public static class TextLines
{
    /// <summary>The role of a text line in the list.</summary>
    public const string Role = "Text";

    /// <summary>Whether the element is a line of text VERA read, not something the system listed.</summary>
    public static bool Is(UiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.Source == ElementSource.Vision && element.Role == Role;
    }
}
