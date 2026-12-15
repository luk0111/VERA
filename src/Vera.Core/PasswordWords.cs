using System.Text.RegularExpressions;

namespace Vera.Core;

/// <summary>
/// Recognises text that is about a password, in the languages the team's apps use and a few common ones.
/// A password itself has no shape, and a field stops being marked as a password once "show password" is pressed, so its label is what is left to go by.
/// </summary>
public static partial class PasswordWords
{
    public static bool Mentions(string? text) =>
        !string.IsNullOrEmpty(text) && (Words().IsMatch(text) || Pin().IsMatch(text));

    // "pass word" too: OCR sometimes adds a space.
    [GeneratedRegex(@"\b(pass\s?words?|pass\s?codes?|pass\s?phrases?|passwd|pwd|parol(?:a|ă|e|ei|ele|elor)|mot de passe|contraseña|passwort|kennwort)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    // Only in capitals: "pin" is an ordinary word.
    [GeneratedRegex(@"\bPIN\b", RegexOptions.CultureInvariant)]
    private static partial Regex Pin();
}
