using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Vera.Core;

/// <summary>
/// Tells whether two readings show the same thing, so the agent knows an action changed nothing and replay knows the screen has settled.
/// It is made from the title, the elements and the texts read, not from the picture's bytes: a blinking cursor must not count as a change.
/// </summary>
public sealed record ScreenFingerprint(string Value)
{
    public static ScreenFingerprint Of(ScreenState screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        var text = new StringBuilder(screen.WindowTitle).Append('\n');
        foreach (var e in screen.Elements)
        {
            text.Append(CultureInfo.InvariantCulture, $"{e.Role}|{e.Name}|{e.Bounds}|{e.IsEnabled}|{e.Value}|{e.Source}\n");
        }

        foreach (var t in screen.Texts)
        {
            text.Append(CultureInfo.InvariantCulture, $"{t.Text}|{t.Bounds}\n");
        }

        return new ScreenFingerprint(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))));
    }

    public bool Matches(ScreenFingerprint other) => other is not null && Value == other.Value;
}
