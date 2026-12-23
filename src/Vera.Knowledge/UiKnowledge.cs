using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Vera.Knowledge;

/// <summary>What VERA knows about apps and the objects on a screen, read from JSON files.</summary>
public sealed partial class UiKnowledge
{
    /// <summary>How a step names the place where an app's text is written.</summary>
    public const string MainWritingArea = "the main writing area";

    // Other words for that place; a writing area's tester words mean it too.
    private static readonly string[] MainPlaceWords = ["main writing area", "main page"];

    // The app itself: written into, it means its main place; checked, it may mean the whole window.
    private static readonly string[] AppWords = ["app", "application", "window"];

    // Not "address field" or "search bar at the top": a page can have one. Romanian too, with and without its accents.
    private static readonly string[] AddressBarWords =
    [
        "address bar", "address and search bar", "search and address bar", "url bar", "location bar",
        "bara de adrese", "bara de adresă", "bara de adresa",
    ];

    // What a browser puts between the parts of a window's title.
    private static readonly string[] TitleSeparators = [" - ", " – ", " — ", " | "];

    // What browsers call themselves in a title, besides their programs' names.
    private static readonly string[] TitleNames = ["mozilla firefox", "chromium"];

    private static readonly char[] Quotes = ['"', '\'', '“', '”', '„', '‘', '’', '«', '»', ' '];

    private static readonly char[] Ends = [.. Quotes, '.'];

    // A misspelled property must not be skipped without a word.
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static readonly Lazy<UiKnowledge> BuiltIn = new(() => Read(Embedded("Objects"), Embedded("Apps")));

    // By role as written, and by role or model word with only its letters.
    private readonly Dictionary<string, ObjectKind> _byRole = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ObjectKind> _byWord = new(StringComparer.OrdinalIgnoreCase);

    // By program and by site, as two lists: "outlook" is one of each.
    private readonly Dictionary<string, AppKind> _byProgram = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AppKind> _bySite = new(StringComparer.OrdinalIgnoreCase);

    private UiKnowledge(IReadOnlyList<ObjectKind> objects, IReadOnlyList<AppKind> apps) => (Objects, Apps) = (objects, apps);

    /// <summary>What the files that come with VERA say, read once.</summary>
    public static UiKnowledge Default => BuiltIn.Value;

    /// <summary>The kinds of objects VERA knows.</summary>
    public IReadOnlyList<ObjectKind> Objects { get; }

    /// <summary>The kinds of apps VERA knows.</summary>
    public IReadOnlyList<AppKind> Apps { get; }

    /// <summary>Reads the kinds from the text of their files.</summary>
    /// <exception cref="FormatException">A file isn't right; the message starts with its name.</exception>
    public static UiKnowledge Read(
        IEnumerable<(string File, string Json)> objects, IEnumerable<(string File, string Json)> apps)
    {
        var kinds = new List<ObjectKind>();
        var appKinds = new List<AppKind>();
        var knowledge = new UiKnowledge(kinds, appKinds);
        foreach (var (file, json) in objects)
        {
            var kind = ReadObject(file, json);
            kinds.Add(kind);
            foreach (var role in kind.Roles)
                knowledge._byRole.TryAdd(role, kind);
            // A word two files share would leave VERA to guess which kind is meant.
            foreach (var word in kind.Roles.Concat(kind.ModelWords))
                if (!knowledge._byWord.TryAdd(Letters(word), kind) && knowledge._byWord[Letters(word)] != kind)
                    throw new FormatException($"{file}: \"{word}\" is already in another file.");
        }

        foreach (var (file, json) in apps)
        {
            var app = ReadApp(file, json);
            appKinds.Add(app);
            Add(knowledge._byProgram, app.Programs, app, file);
            Add(knowledge._bySite, app.Sites, app, file);
        }

        return knowledge;
    }

    /// <summary>The kind that has this role, written exactly so; null when none does.</summary>
    public ObjectKind? KindOf(string role) => _byRole.GetValueOrDefault(role);

    /// <summary>VERA's role for a model's word, such as Edit for "text_field"; null when unknown.</summary>
    public string? RoleOf(string? modelWord) =>
        modelWord is null ? null : _byWord.GetValueOrDefault(Letters(modelWord))?.Role;

    /// <summary>
    /// The kind of app, by its program's name. In a browser the window's title also counts: a site VERA knows gives its
    /// kind. A title comes from any web page, so it is only compared, never followed.
    /// </summary>
    public AppKind AppOf(string program, string windowTitle)
    {
        var app = ProgramKind(program);
        return app.IsBrowser ? SiteIn(windowTitle) ?? app : app;
    }

    /// <summary>Whether the program is a browser, whichever site is open in it.</summary>
    public bool IsBrowser(string program) => ProgramKind(program).IsBrowser;

    /// <summary>
    /// A browser window's title without the browser's own name at its end, so that name isn't taken for a site's: "New Tab - Google Chrome" isn't about
    /// google.com. A profile's name goes with it: Chrome on a Mac writes one after its name, Edge one before it.
    /// </summary>
    public string WithoutBrowser(string windowTitle)
    {
        ArgumentNullException.ThrowIfNull(windowTitle);
        if (IsBrowserName(windowTitle))
        {
            return "";
        }

        var cuts = TitleCut().Matches(windowTitle);
        for (var i = cuts.Count - 1; i >= Math.Max(0, cuts.Count - 2); i--)
        {
            var start = cuts[i].Index + cuts[i].Length;
            var end = i + 1 < cuts.Count ? cuts[i + 1].Index : windowTitle.Length;
            if (IsBrowserName(windowTitle[start..end]))
            {
                return EdgeProfile().Replace(windowTitle[..cuts[i].Index], "");
            }
        }

        return windowTitle;
    }

    /// <summary>Whether a step's words for an element mean the app's main place to write, as "the page" does.</summary>
    /// <param name="description">The step's words for the element.</param>
    /// <param name="appMeansIt">Whether "the app", "the application" and "the window" mean it too, as when typing; in a check they mean the whole window.</param>
    public bool MeansMainPlace(string description, bool appMeansIt = true)
    {
        var words = Named(description);
        return MainPlaceWords.Contains(words, StringComparer.OrdinalIgnoreCase)
            || (appMeansIt && AppWords.Contains(words, StringComparer.OrdinalIgnoreCase))
            || Objects.Any(o => o.Id == "writing-area" && o.TesterWords.Contains(words, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a step means the main place to write in an app of this kind. Read or clicked, "the page" is that place only where one fills the middle of the window,
    /// as in an editor: in a chat it is the messages, and only <see cref="MainWritingArea"/> means the message box.
    /// </summary>
    /// <param name="description">The step's words for the element.</param>
    /// <param name="types">Whether the step types into the element.</param>
    public bool MeansMainPlace(string description, AppKind app, bool types)
    {
        ArgumentNullException.ThrowIfNull(app);
        return types || app.Writes?.Part == WindowPart.Middle
            ? MeansMainPlace(description, appMeansIt: types)
            : string.Equals(Named(description), Named(MainWritingArea), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a step's words for an element mean a browser's address bar, and not the address on a page or a search field there.</summary>
    /// <param name="description">The step's words for the element.</param>
    public static bool MeansAddressBar(string description)
    {
        var name = AtTheTop().Replace(Named(description), "");
        return AddressBarWords.Any(words => string.Equals(name, words, StringComparison.OrdinalIgnoreCase)
            || (name.EndsWith(" " + words, StringComparison.OrdinalIgnoreCase) && IsTheBrowser(name[..^words.Length]))
            || (name.StartsWith(words + " ", StringComparison.OrdinalIgnoreCase) && Whose().Match(name[words.Length..]) is { Success: true } whose && IsTheBrowser(whose.Groups["whose"].Value)));
    }

    // "the browser" or its name, as in "Chrome's".
    private static bool IsTheBrowser(string words)
    {
        var name = Article().Replace(words.Trim(), "");
        name = name.EndsWith("'s", StringComparison.Ordinal) || name.EndsWith("’s", StringComparison.Ordinal) ? name[..^2] : name;
        return name.ToLowerInvariant() is "browser" or "browserului" or "google chrome" or "microsoft edge" or "edge" || Default.IsBrowserName(name);
    }

    private AppKind ProgramKind(string program) => _byProgram.GetValueOrDefault(
        program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? program[..^4] : program, AppKind.Unknown);

    // Edge writes a zero-width space in its name.
    private bool IsBrowserName(string text)
    {
        var name = text.Replace("\u200b", "", StringComparison.Ordinal).Trim();
        return IsBrowser(name) || TitleNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    // The words without quotes, article and a final full stop. Trim() first and last: line breaks and tabs too, outside the quotes and inside them.
    private static string Named(string description) =>
        Article().Replace(description.Trim().Trim(Quotes).Trim(), "").Trim().TrimEnd(Ends).Trim(Quotes).Trim();

    // A site puts its name near the end of the title, before the browser's; further back are the page's own words.
    private AppKind? SiteIn(string title) =>
        title.Split(TitleSeparators, StringSplitOptions.None)
            .TakeLast(4)
            .Reverse()
            .Select(part => _bySite.GetValueOrDefault(UnreadCount().Replace(part.Trim(), "")))
            .FirstOrDefault(app => app is not null);

    [GeneratedRegex(@"\s+at the top(?: of the (?:window|screen|browser))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AtTheTop();

    [GeneratedRegex(@"^\s+(?:of|in|from|a|din)\s+(?<whose>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Whose();

    [GeneratedRegex(@"^(the|an|a)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex Article();

    // The same as TitleSeparators; the space after one can also be the space before the next.
    [GeneratedRegex(@" [-–—|](?= )")]
    private static partial Regex TitleCut();

    // The names Edge gives a profile by itself. Any other could as well be a site's.
    [GeneratedRegex(@" - (?:Personal|Work|Profile \d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex EdgeProfile();

    // "(3) " before a site's name.
    [GeneratedRegex(@"^\(\d+\)\s*")]
    private static partial Regex UnreadCount();

    // A program or a site two files share would leave VERA to guess the kind of app.
    private static void Add(Dictionary<string, AppKind> byWord, IReadOnlyList<string> words, AppKind app, string file)
    {
        foreach (var word in words)
            if (!byWord.TryAdd(word, app) && byWord[word] != app)
                throw new FormatException($"{file}: \"{word}\" is already in another file.");
    }

    private static bool HasBlank(IReadOnlyList<string>? words) => words?.Any(string.IsNullOrWhiteSpace) == true;

    private static string Letters(string word) => string.Concat(word.Where(char.IsLetter));

    private static ObjectKind ReadObject(string file, string json)
    {
        var kind = Parse<ObjectKind>(file, json);
        // The serializer leaves out what a file leaves out as null.
        if (kind is null || string.IsNullOrWhiteSpace(kind.Id) || string.IsNullOrWhiteSpace(kind.LooksLike)
            || kind.Roles is not { Count: > 0 } || kind.Can is null
            || HasBlank(kind.Roles) || HasBlank(kind.Can) || HasBlank(kind.ModelWords) || HasBlank(kind.TesterWords))
            throw new FormatException($"{file}: id, roles, can and looksLike are needed, with no empty words.");

        return kind with { ModelWords = kind.ModelWords ?? [], TesterWords = kind.TesterWords ?? [] };
    }

    private static AppKind ReadApp(string file, string json)
    {
        var app = Parse<AppKind>(file, json);
        if (app is null || string.IsNullOrWhiteSpace(app.Id) || string.IsNullOrWhiteSpace(app.Name)
            || HasBlank(app.Programs) || HasBlank(app.Sites)
            || app.Writes is { } writes && (!Enum.IsDefined(writes.Part) || string.IsNullOrWhiteSpace(writes.Description)))
            throw new FormatException(
                $"{file}: id and name are needed, with no empty words; writes needs part and description.");

        return app with { Programs = app.Programs ?? [], Sites = app.Sites ?? [] };
    }

    private static T? Parse<T>(string file, string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json);
        }
        catch (JsonException e)
        {
            throw new FormatException($"{file}: {e.Message}", e);
        }
    }

    // The files of one folder, built into this library.
    private static IEnumerable<(string File, string Json)> Embedded(string folder)
    {
        var assembly = typeof(UiKnowledge).Assembly;
        var prefix = $"{assembly.GetName().Name}.{folder}.";
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            yield return (name[prefix.Length..], reader.ReadToEnd());
        }
    }
}
