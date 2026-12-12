using Vera.Core;

namespace Vera.Application;

/// <summary>Whether exact text is on a screen, case ignored: in a line VERA read, or in an element's name or value. Nothing is sent to the model.</summary>
internal static class ExactText
{
    public static bool IsOn(ScreenState screen, string text)
    {
        ArgumentNullException.ThrowIfNull(screen);
        return screen.Texts.Any(t => Has(t.Text, text)) || screen.Elements.Skip(1).Any(e => Has(e.Name, text) || Has(e.Value, text));
    }

    private static bool Has(string? where, string what) => where is not null && where.Contains(what, StringComparison.OrdinalIgnoreCase);
}
