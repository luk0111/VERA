using System.Collections.Concurrent;

using Vera.Llm;
using Vera.Replay;

namespace Vera.Application;

/// <summary>
/// The tester's answers to "cover them before the model sees the page?", one per app, or per site in a browser (the same key memory uses, #37),
/// kept until VERA closes. Each window the chat reads is given its app's or site's answer in <see cref="PrivacyChoice"/>;
/// a window not answered for sends nothing private.
/// </summary>
public sealed class PrivacyAnswers(PrivacyChoice choice)
{
    private static readonly IReadOnlySet<PrivateKind> Nothing = new HashSet<PrivateKind>();

    private readonly ConcurrentDictionary<string, IReadOnlySet<PrivateKind>> _answers = new(StringComparer.Ordinal);

    // The titles read for each app or site, so a new answer reaches the pages read before too.
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte>> _titles = new(StringComparer.Ordinal);

    /// <summary>Gives the window its app's or site's answer.</summary>
    /// <returns>True when the window has private things and nobody answered for its app or site yet: ask, then call <see cref="Answer"/>.</returns>
    public bool Apply(ChatAppContext app)
    {
        ArgumentNullException.ThrowIfNull(app);
        Seen(app);
        if (_answers.TryGetValue(Key(app), out var send))
        {
            choice.Remember(app.WindowTitle, send);
            return false;
        }

        choice.Remember(app.WindowTitle, Nothing);
        return app.PrivateFound.Count > 0;
    }

    /// <summary>The tester's answer for the window's app or site: the kinds to send as they are.</summary>
    public void Answer(ChatAppContext app, IReadOnlySet<PrivateKind> send)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(send);
        _answers[Key(app)] = send;
        foreach (var title in Seen(app).Keys.Where(t => t != app.WindowTitle))
        {
            choice.Remember(title, send);
        }

        // Last, so the chat's own text follows this window.
        choice.Remember(app.WindowTitle, send);
    }

    /// <summary>The answer for the window's app or site; null when nobody answered yet.</summary>
    public IReadOnlySet<PrivateKind>? For(ChatAppContext app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return _answers.TryGetValue(Key(app), out var send) ? send : null;
    }

    /// <summary>E.g. "an account number (IBAN), a code and words from your hide list", in a fixed order.</summary>
    public static string Describe(IEnumerable<PrivateKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var names = kinds.Distinct().Order().Select(Name).ToList();
        return names.Count <= 1 ? string.Concat(names) : $"{string.Join(", ", names[..^1])} and {names[^1]}";
    }

    /// <summary>One kind in plain words.</summary>
    public static string Name(PrivateKind kind) => kind switch
    {
        PrivateKind.Email => "an email address",
        PrivateKind.Phone => "a phone number",
        PrivateKind.CardNumber => "a card number",
        PrivateKind.Iban => "an account number (IBAN)",
        PrivateKind.Code => "a code",
        PrivateKind.Password => "a password written in the text",
        PrivateKind.LoginValue => "what is typed in a login field",
        PrivateKind.HideWord => "words from your hide list",
        _ => kind.ToString(),
    };

    private ConcurrentDictionary<string, byte> Seen(ChatAppContext app)
    {
        var titles = _titles.GetOrAdd(Key(app), _ => new(StringComparer.Ordinal));
        titles[app.WindowTitle] = 0;
        return titles;
    }

    // A browser window whose title names no site is answered for by its title alone.
    private static string Key(ChatAppContext app) => AppMemory.Key(app.Name, app.WindowTitle) ?? $"{app.Name} - {app.WindowTitle}";
}
