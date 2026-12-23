using System.Text.RegularExpressions;
using Vera.Core;
using Vera.Knowledge;

namespace Vera.Application;

/// <summary>Whether a place is on the site a test is about.</summary>
public enum SiteMatch
{
    Yes,
    No,

    /// <summary>The site can't be read, and the title doesn't name it.</summary>
    Unknown,
}

/// <summary>The site a test is about.</summary>
/// <param name="Host">In lower case and without <c>www.</c>, e.g. <c>wikipedia.org</c>.</param>
public sealed partial record TestSite(string Host)
{
    // The longest name a site can have.
    private const int MaxLength = 253;

    // A shorter name counts in a title only when it stands by itself there, e.g. "Home / X".
    private const int ShortestWord = 3;

    /// <summary>
    /// The site of an address a model wrote, which VERA may type into the address bar: null unless it is an <c>http(s)</c> address or a site with or without
    /// a path, with no user name or port, and a name of only English letters, digits, dots and hyphens.
    /// </summary>
    public static TestSite? Read(string? address) =>
        address?.Trim() is { } text && PlainStart().IsMatch(text)
        && PageAddresses.HostOf(text) is { Length: <= MaxLength } host && host.Contains('.', StringComparison.Ordinal)
            ? new TestSite(host)
            : null;

    /// <summary>The site that opens when this text is typed into the address bar; null when it isn't an address. More is allowed than in <see cref="Read"/>, such as a port or
    /// <c>localhost</c>, where a site that is still being built runs: a tester types those, and a model may not.</summary>
    internal static TestSite? Typed(string text) =>
        Read(text) ?? (PageAddresses.HostOf(text) is { } host ? Read(host) ?? (host == "localhost" ? new TestSite(host) : null) : null);

    /// <summary>The site whose address this step types, wherever it types it; null when it types something else, or a secret.</summary>
    internal static TestSite? TypedBy(TypeStep step) => SecretPlaceholder.FindNames(step.Text).Count == 0 ? Typed(step.Text) : null;

    /// <summary>The site these two steps open in a browser, by typing its address into the address bar and pressing enter; null when they do something else.</summary>
    internal static TestSite? OpenedBy(StepCommand? first, StepCommand? second) =>
        first is TypeStep type && UiKnowledge.MeansAddressBar(type.Target) && IsEnter(second) ? TypedBy(type) : null;

    internal static bool IsEnter(StepCommand? step) => step is PressStep { Keys: var keys } && keys.ToLowerInvariant() is "enter" or "return";

    /// <summary>
    /// Whether the place is on this site. A site often sends you to another part of itself, such as another language, or opens at another address and names
    /// itself at the end of the title, as gmail.com does on mail.google.com: those count too. On a browser's warning nobody can tell, as it may be about this site.
    /// </summary>
    public SiteMatch Match(PlaceNow place)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (place.IsErrorPage)
        {
            return place.CouldntOpen ? SiteMatch.No : SiteMatch.Unknown;
        }

        if (place.Host is { } host)
        {
            return Includes(host) || EndsWithName(place.Title) ? SiteMatch.Yes : SiteMatch.No;
        }

        return !IsIpAddress(Host) && IsNamedIn(place.Title) && !IsSearchedForIn(place.Title) ? SiteMatch.Yes : SiteMatch.Unknown;
    }

    /// <summary>Whether typing this text into the address bar goes to this site.</summary>
    internal bool IsAddressedBy(string text) => Typed(text) is { } site && Includes(site.Host);

    // The numbers of an IP address aren't names, so a part of one says nothing.
    private bool Includes(string host) =>
        host == Host || (!IsIpAddress(host) && !IsIpAddress(Host) && (IsUnder(host, Host) || IsUnder(Host, host) || AreSiblings(host, Host)));

    /// <summary>
    /// Whether a page the browser shows instead of a site, with this title, says that this site couldn't be opened: Chrome and Edge title that one with
    /// the site's address, and a warning about the site with words.
    /// </summary>
    internal bool IsErrorTitle(string title) =>
        Match(new PlaceNow(null, title, FromPage: false)) == SiteMatch.Yes
        || title.StartsWith(Host, StringComparison.OrdinalIgnoreCase) || title.StartsWith("www." + Host, StringComparison.OrdinalIgnoreCase);

    // The site's own name, without its ending: "wikipedia" for en.wikipedia.org, "x" for x.com.
    private string Name => Host.Split('.').SkipLast(1).DefaultIfEmpty(Host).MaxBy(label => label.Length)!;

    // Sites put their own name last. Before it are the page's words, which can name any site: "wikipedia - Google Search".
    private bool EndsWithName(string windowTitle) =>
        !IsIpAddress(Host) && TitleCut().Split(UiKnowledge.Default.WithoutBrowser(windowTitle))[^1].Trim().Equals(Name, StringComparison.OrdinalIgnoreCase);

    private bool IsNamedIn(string windowTitle)
    {
        var title = UiKnowledge.Default.WithoutBrowser(windowTitle);
        var name = Name;
        var word = Regex.Escape(name);

        // One or two letters are in many titles by chance.
        var pattern = name.Length < ShortestWord
            ? $@"\A{word}(?:\z| [-|/–—] )| [-|/–—] {word}\z"
            : $@"(?<![\p{{L}}\p{{N}}]){word}(?![\p{{L}}\p{{N}}])";
        return Regex.IsMatch(title.Trim(), pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // "https://www.wikipedia.org - Google Search": the address that was searched for, then words that don't name the site.
    private bool IsSearchedForIn(string windowTitle) =>
        UiKnowledge.Default.WithoutBrowser(windowTitle).Trim().Split((char[]?)null, 2) is [var first, var rest]
        && PageAddresses.HostOf(first) is { } host && Includes(host) && !IsNamedIn(rest);

    private static bool IsIpAddress(string host) => Uri.CheckHostName(host) is UriHostNameType.IPv4 or UriHostNameType.IPv6;

    private static bool IsUnder(string host, string site) => host.EndsWith("." + site, StringComparison.Ordinal);

    // en.wikipedia.org and ro.wikipedia.org are one site; bbc.co.uk and itv.co.uk aren't.
    private static bool AreSiblings(string a, string b) =>
        a.Split('.') is [_, .. var rest] && b.Split('.') is [_, .. var other]
        && rest.Length >= 2 && rest[0] is not ("co" or "com" or "org" or "net" or "gov" or "edu" or "ac")
        && rest.SequenceEqual(other);

    [GeneratedRegex(@" [-|–—] ")]
    private static partial Regex TitleCut();

    // Up to the path: names with dots between them and nothing else, so no user name, port or letters that only look like English ones.
    [GeneratedRegex(@"^(?:[Hh][Tt][Tt][Pp][Ss]?://)?[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+(?=[/?#]|\z)", RegexOptions.CultureInvariant)]
    private static partial Regex PlainStart();
}
