using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>The app's window as a picture, for recording steps (#160).</summary>
internal interface IPictureWindow
{
    /// <summary>Whether the app is what the mouse is on at the point, inside the part of the window VERA reads.</summary>
    bool IsAt(int x, int y);

    /// <summary>The lines of text in the window now, in screen pixels, or null when the window can't be seen.</summary>
    Task<IReadOnlyList<ScreenText>?> ReadAsync();
}

/// <summary>A spot the tester clicked, named as <see cref="PictureText.At"/> does.</summary>
internal sealed record PictureSpot(string Role, string Name, int X, int Y);

/// <summary>
/// What the tester clicks and types in an app VERA can only see (#160), e.g. inside Remote Desktop: from readings of its text, without the AI model.
/// Typed text counts as visible only if it newly appeared on the screen since the typing began. Passwords show as dots, so they never do.
/// </summary>
/// <param name="now">The clock the events' times come from.</param>
internal sealed partial class PictureElements(IPictureWindow window, Func<long> now) : IRecordedElements<PictureSpot>
{
    // How long the app gets to react to a click or a key before a look while the pointer moves, and how old the last look may get then.
    private const long ReactMilliseconds = 150;
    private const long OldMilliseconds = 500;

    // In heights of the text: how far a next line's start may be to the side, and how far it may be under the last one.
    private const double NextLineSide = 1;
    private const double NextLineUnder = 2;

    // The shortest word that is still told apart from others when the text cursor changed its end.
    private const int CursorWord = 3;

    // Typed texts that didn't show, and where the others did. In memory only: they may be passwords. Neither can make the same text visible later:
    // with "admin" as the user name and the password, a user name that shows late must not give the password away.
    private readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Text, ScreenRect Place)> _shown = [];

    private Reading? _last;
    private long _changed = long.MinValue;

    // The screen as the typing began, and every reading since.
    private Reading? _before;
    private readonly List<Reading> _since = [];
    private bool _typing;

    // Where the last typed text shows.
    private ScreenRect? _lastText;

    public bool TypesFromKeys => true;

    public PictureSpot? At(int x, int y) => SpotAt(x, y, Read());

    public PictureSpot? At(int x, int y, long time) => SpotAt(x, y, _last is { } last && last.Started >= _changed && last.Done <= time ? last : Read());

    public bool IsOver(int x, int y) => window.IsAt(x, y);

    public void Look()
    {
        if (_last is not { } last
            || (last.Started < _changed && now() - _changed >= ReactMilliseconds)
            || now() - last.Done > OldMilliseconds)
        {
            Read();
        }
    }

    public void Changed(long time) => _changed = time;

    public bool NeedsNext(PictureSpot element) => element.Role == PictureText.IconNear;

    public void TypingStarts()
    {
        _before = _last is { } last && last.Started >= _changed ? last : Read();
        _since.Clear();
        _typing = true;
    }

    public TypedInto Typed(PictureSpot? clicked, string text)
    {
        var words = Words().Matches(text).Select(m => m.Value).ToArray();
        var key = string.Join(' ', words);
        var place = _since.Select(r => NewPlace(r, words, key, clicked)).FirstOrDefault(p => p is not null) ?? NewPlace(Read(), words, key, clicked);
        var before = _before?.Lines ?? [];
        var (role, name) = NameOf(clicked, place, before);
        var last = clicked is null ? _lastText : null;
        (_before, _typing, _lastText) = (null, false, place);
        _since.Clear();

        // A click on a text, e.g. a placeholder, says which field it is. The text nearest to a click in an empty field may be another field's label.
        var on = clicked is { Role: PictureText.OnText } ? clicked.Name : null;
        if (place is null || _hidden.Contains(key) || PasswordWords.Mentions(name) || PasswordWords.Mentions(on))
        {
            _hidden.Add(key);
            _lastText = null;
            return new TypedInto(role, name, TypedAs.Hidden);
        }

        _shown.Add((key, place));
        return new TypedInto(role, name, last is not null && IsUnder(last, place) ? TypedAs.NextLine : TypedAs.Visible);
    }

    public PictureSpot? FocusedTextField() => null;

    public string Role(PictureSpot element) => element.Role;

    public string Name(PictureSpot element) => element.Name;

    public bool IsPassword(PictureSpot element) => false;

    public bool IsTextArea(PictureSpot element) => false;

    public string? Text(PictureSpot element) => null;

    public bool HasSubmenu(PictureSpot element) => false;

    // The recorder handles one event at a time on its own task and the hooks have their own thread, so waiting here holds up nothing else.
    private Reading Read()
    {
        var started = now();
        var lines = window.ReadAsync().GetAwaiter().GetResult();
        var reading = new Reading(started, now(), lines);
        _last = reading;
        if (_typing)
        {
            _since.Add(reading);
        }

        return reading;
    }

    private PictureSpot? SpotAt(int x, int y, Reading reading)
    {
        if (!window.IsAt(x, y))
        {
            return null;
        }

        var (role, name) = PictureText.At(reading.Lines ?? [], x, y);
        return new PictureSpot(role, name, x, y);
    }

    // The field's label, from where the text shows: a click can open a dialog whose field has the focus already, or be right of the text that was in the field.
    // The labels come from before the typing, when the text itself wasn't there to be taken for one. Of the texts about a password, the shortest is
    // the label: an address or a title can have the word too.
    private static (string Role, string Name) NameOf(PictureSpot? clicked, ScreenRect? place, IReadOnlyList<ScreenText> before)
    {
        if (place is not null)
        {
            return PictureText.FieldLabel(before, place.X, place.Y + (place.Height / 2));
        }

        (string Role, string Name) label = clicked is null ? (PictureText.FieldNear, "") : PictureText.FieldLabel(before, clicked.X, clicked.Y);
        return label.Name.Length > 0 ? label : (PictureText.FieldNear, PictureText.Names(before).Where(PasswordWords.Mentions).MinBy(n => n.Length) ?? "");
    }

    private static bool OnRow(PictureSpot spot, ScreenRect place) => spot.Y >= place.Y - place.Height && spot.Y <= place.Y + (2 * place.Height);

    // Where the text shows in the reading and didn't before the typing, or null. In several new places (a search box and its results),
    // the clicked row is where it was typed, then the one with the same capitals.
    private ScreenRect? NewPlace(Reading reading, string[] words, string key, PictureSpot? clicked)
    {
        if (words.Length == 0 || reading.Lines is null || _before?.Lines is not { } before)
        {
            return null;
        }

        var old = Places(before, words, key, clicked);
        var places = Places(reading.Lines, words, key, clicked);
        return places.Count <= old.Count ? null : places
            .OrderBy(p => old.Exists(o => Overlap(o.Place, p.Place)))
            .ThenByDescending(p => clicked is not null && OnRow(clicked, p.Place))
            .ThenByDescending(p => p.SameCapitals)
            .First().Place;
    }

    // Where the words are, one after the other, except where the same text already showed when it was typed earlier.
    private List<(ScreenRect Place, bool SameCapitals)> Places(IReadOnlyList<ScreenText> lines, string[] words, string key, PictureSpot? clicked)
    {
        var places = new List<(ScreenRect Place, bool SameCapitals)>();
        foreach (var line in lines)
        {
            var shown = Words().Matches(line.Text);
            for (var i = 0; i + words.Length <= shown.Count; i++)
            {
                var read = shown.Skip(i).Take(words.Length).Select(m => m.Value).ToArray();
                if (!Same(words, read) && !WithCursor(words, read))
                {
                    continue;
                }

                var end = shown[i + words.Length - 1];
                var place = PictureText.PlaceOf(line, shown[i].Index, end.Index + end.Length);
                if (Same(words, read) || (clicked is not null && OnRow(clicked, place) && !IsEarlier(read, place)))
                {
                    places.Add((place, words.SequenceEqual(read)));
                }
            }
        }

        places.RemoveAll(p => _shown.Exists(s => s.Text.Equals(key, StringComparison.OrdinalIgnoreCase) && Overlap(s.Place, p.Place)));
        return places;
    }

    private static bool Same(string[] words, string[] read) => words.SequenceEqual(read, StringComparer.OrdinalIgnoreCase);

    // The text cursor right after the last word is read as part of it: "tester|" as "tested", "hello|" as "hellol", "Anna|" as "Ann".
    private static bool WithCursor(string[] words, string[] read) =>
        words.Length == read.Length
        && words[^1].Length >= CursorWord
        && read[^1].Length <= words[^1].Length + 1
        && read[^1].StartsWith(words[^1][..^1], StringComparison.OrdinalIgnoreCase)
        && Same(words[..^1], read[..^1]);

    // Whether what was read can be another text typed earlier, with the cursor: a user name must not pass for a password like it.
    private bool IsEarlier(string[] read, ScreenRect place) =>
        _shown.Exists(s => Overlap(s.Place, place) && IsRead(s.Text, read)) || _hidden.Any(h => IsRead(h, read));

    private static bool IsRead(string text, string[] read) => text.Split(' ') is var words && (Same(words, read) || WithCursor(words, read));

    private static bool IsUnder(ScreenRect last, ScreenRect next)
    {
        var gap = next.Y - (last.Y + last.Height);
        return next.Y > last.Y && gap <= NextLineUnder * last.Height && Math.Abs(next.X - last.X) <= NextLineSide * last.Height;
    }

    private static bool Overlap(ScreenRect a, ScreenRect b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    [GeneratedRegex(@"\S+", RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    /// <summary>The window's text, and when reading it began and ended. No lines: the window couldn't be seen.</summary>
    private sealed record Reading(long Started, long Done, IReadOnlyList<ScreenText>? Lines);
}
