using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Application;

/// <summary>
/// Whether exact text is on a screen, case ignored: in a line VERA read, or in an element's name or value. Nothing is sent to the model.
/// Curly quotes, "…" and runs of spaces count as the ', " , "..." and single space a tester types.
/// </summary>
internal static partial class ExactText
{
    public static bool IsOn(ScreenState screen, string text)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var wanted = Plain(text);
        return screen.Texts.Any(t => Has(t.Text, wanted)) || screen.Elements.Skip(1).Any(e => Has(e.Name, wanted) || Has(e.Value, wanted));
    }

    private static bool Has(string? where, string what) => where is not null && Plain(where).Contains(what, StringComparison.OrdinalIgnoreCase);

    private static string Plain(string text) => Spaces().Replace(
        text.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace("…", "...", StringComparison.Ordinal),
        " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
