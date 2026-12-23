using System.Globalization;
using System.Text;

using Vera.Application;
using Vera.Llm;

namespace Vera.Desktop.Services;

/// <summary>Names and sentences for people who don't know VERA's inside.</summary>
internal static class Words
{
    private const int Longest = 80;
    private const int LongestNotice = 120;

    /// <inheritdoc cref="AppNames.Shown"/>
    public static string AppName(string name) => AppNames.Shown(name);

    /// <summary>A shortcut as a tip shows it, e.g. <c>Ctrl+S</c>, or <c>⌘S</c> on a Mac.</summary>
    public static string Keys(string key) => !OperatingSystem.IsMacOS() ? $"Ctrl+{key}" : $"⌘{(key == "Enter" ? "↩" : key)}";

    /// <summary>At most 80 characters, or <paramref name="longest"/>, then <c>…</c>.</summary>
    public static string Short(string text, int longest = Longest)
    {
        if (text.Length <= longest)
        {
            return text;
        }

        // A flag or a joined emoji is many characters, and a part of one is another sign.
        var end = 0;
        while (end + StringInfo.GetNextTextElementLength(text, end) is var next && next <= longest)
        {
            end = next;
        }

        return $"{text[..end].TrimEnd()}…";
    }

    /// <summary>As a notification shows it: one line of at most 120 characters.</summary>
    public static string Notice(string text) =>
        Short(OneLine(text), LongestNotice - 1);

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>e.g. <c>VERA Insert a rectangle 2026-12-23.html</c>, at most 80 characters.</summary>
    public static string ReportFile(string about, DateTimeOffset when)
    {
        // Windows allows the fewest signs, and the file is sent to others.
        const string NotInAName = "\"<>:/\\|?*";
        var plain = string.Concat(about.EnumerateRunes().Select(r => Rune.IsControl(r) || r == Rune.ReplacementChar || NotInAName.Contains(r.ToString()) ? " " : r.ToString()));
        var end = $"{when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.html";
        var name = Short(OneLine(plain), Longest - $"VERA … {end}".Length);
        return name.Length == 0 ? $"VERA {end}" : $"VERA {name} {end}";
    }

    /// <summary>e.g. <c>today 12:00</c>, or <c>22 Dec 18:40</c>.</summary>
    public static string When(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        return local.Date == DateTime.Today
            ? local.ToString("'today' HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>Every word of the search is in one of the texts. Case and marks, as in <c>ș</c> or <c>ă</c>, don't matter.</summary>
    public static bool Matches(string search, params string[] texts)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .All(word => texts.Any(text => compare.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0));
    }

    /// <summary>What a reader of the steps can fix, without the list of every command.</summary>
    public static string StepProblem(FormatException error) =>
        error.Message.StartsWith("Unknown command", StringComparison.Ordinal) || error.Message.StartsWith("A step starts with", StringComparison.Ordinal)
            ? "VERA doesn't know this step. Start with click, type, press, scroll, drag or expect, e.g. click the search button."
            : error.Message;

    public static string Covered(CoverKinds kinds)
    {
        if (!kinds.HasFlag(CoverKinds.PrivateText))
        {
            return "Passwords and emails are not covered: the AI sees them";
        }

        return (kinds & ~CoverKinds.Default) == CoverKinds.None && kinds.HasFlag(CoverKinds.Documents)
            ? "Passwords, emails, and ID details are covered before the AI sees them"
            : $"Covered before the AI sees them: {PrivacyChoices.Describe(kinds)}";
    }

    /// <summary>Null for a kind this system can't find in a picture.</summary>
    public static string? Cover(CoverKinds kind) => kind switch
    {
        CoverKinds.PrivateText => "Passwords, emails, phone numbers, codes, card and ID numbers",
        CoverKinds.Faces => "Faces",
        CoverKinds.Documents => OperatingSystem.IsWindows() ? null : "ID cards and passports with a photo",
        CoverKinds.Codes => OperatingSystem.IsWindows() ? null : "QR codes and barcodes",
        CoverKinds.Numbers => "Every number on the screen",
        CoverKinds.Typed => "Everything typed in fields",
        CoverKinds.Photos => "Every photo",
        _ => null,
    };

    /// <summary>Who gets the pictures.</summary>
    public static string Company(ConfiguredModel model) => model.Provider == "Gemini" ? "Google" : model.DisplayName;

    public static string ModelName(ConfiguredModel model) => model.NeedsApiKey ? $"{model.DisplayName} (online)" : $"{model.DisplayName} (on this computer, slower)";

    /// <summary>What <see cref="ModelBusy.Now"/> says, short enough to fit beside <c>Step 12 of 12</c> in the small window.</summary>
    public static string? Waiting(string? now) => now?.Replace($"{ModelBusy.LimitReached}, trying again in", "Model limit reached, waiting", StringComparison.Ordinal);

    /// <summary>Leaves out the sentence that sends the tester to a menu only the terminal app has.</summary>
    public static string WithoutTerminalMenu(string message) =>
        string.Join(". ", message.Split(". ").Where(s => !s.Contains("Settings →", StringComparison.Ordinal))) is { Length: > 0 } rest
            ? rest.TrimEnd('.') + "."
            : message;
}
