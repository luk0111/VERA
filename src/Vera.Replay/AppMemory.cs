using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vera.Replay;

/// <summary>
/// Which element each step used in an app, learned from runs that passed (#37), so the next run tries it before asking the AI.
/// One file per app, and per site in browsers: every website is the same app there, and "the search button" of one site isn't another's.
/// </summary>
public sealed partial class AppMemory
{
    // App names as Mac and Windows give them, lowercased.
    private static readonly HashSet<string> Browsers =
        ["safari", "google chrome", "chrome", "opera", "microsoft edge", "msedge", "edge", "firefox", "mozilla firefox", "arc", "brave browser", "brave"];

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // 2: only places where something visibly happened. Files from before may hold others, so they count as empty.
    private const int Version = 2;

    private readonly string _file;
    private readonly string _key;
    private readonly Dictionary<string, ElementRecord> _elements;

    private AppMemory(string file, string key, Dictionary<string, ElementRecord> elements)
    {
        _file = file;
        _key = key;
        _elements = elements;
    }

    /// <summary>
    /// What memory is kept under: the app's name, and in a browser also the site, read from the window title
    /// (the last part once the browser's name is dropped, without digits: <c>Inbox (3) - Gmail - Opera</c> is <c>Opera - Gmail</c>).
    /// </summary>
    /// <returns>Null for a browser window whose title names no site: nothing is remembered for it.</returns>
    public static string? Key(string app, string windowTitle)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(windowTitle);
        if (!Browsers.Contains(Plain(app).ToLowerInvariant().Replace(".exe", "", StringComparison.Ordinal)))
        {
            return app;
        }

        var site = TitleParts().Split(Plain(windowTitle))
            .Select(p => p.Trim())
            .Where(p => p.Length > 0 && !Browsers.Contains(p.ToLowerInvariant()))
            .LastOrDefault() is { } last
            ? Spaces().Replace(Digits().Replace(last, ""), " ").Trim()
            : "";
        return site.Length == 0 ? null : $"{app} - {site}";
    }

    /// <summary>The memory for the app and window, read from <paramref name="directory"/>; empty when there is none yet or it can't be read.</summary>
    /// <returns>Null when nothing may be remembered for that window (<see cref="Key"/>).</returns>
    public static AppMemory? Open(string directory, string app, string windowTitle)
    {
        if (Key(app, windowTitle) is not { } key)
        {
            return null;
        }

        var file = Path.Combine(directory, $"{string.Concat(key.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' or ':' ? '_' : c))}.json");
        Dictionary<string, ElementRecord> elements = [];
        try
        {
            if (File.Exists(file) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), Options) is { Version: >= Version } saved)
            {
                elements = new Dictionary<string, ElementRecord>(saved.Elements, StringComparer.Ordinal);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // A memory that can't be read is started again: the AI is asked, as without one.
        }

        return new AppMemory(file, key, elements);
    }

    /// <summary>The element remembered for a step looking for <paramref name="description"/>; null when there is none.</summary>
    public ElementRecord? Find(string description) => _elements.GetValueOrDefault(Normal(description));

    /// <summary>Forgets the element remembered for <paramref name="description"/>. False when there was none.</summary>
    public bool Forget(string description) => _elements.Remove(Normal(description));

    public void Remember(string description, ElementRecord element) => _elements[Normal(description)] = element;

    /// <exception cref="IOException">The file can't be written.</exception>
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, JsonSerializer.Serialize(new Saved(_key, Version, _elements), Options));
    }

    // "Click  The Search Button" and "click the search button" look for the same thing.
    private static string Normal(string description) => Spaces().Replace(description.Trim(), " ").ToLowerInvariant();

    // Edge writes "Microsoft​ Edge"; zero-width spaces and the like are dropped.
    private static string Plain(string text) => string.Concat(text.Where(c => c is not ('​' or '‌' or '‍' or '⁠' or '﻿')));

    [GeneratedRegex(@"\s+[-|·—–]\s+")]
    private static partial Regex TitleParts();

    [GeneratedRegex(@"\(?\d+\)?")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private sealed record Saved(string Key, int Version, Dictionary<string, ElementRecord> Elements);
}
