using System.Text.RegularExpressions;

using Vera.Core;

namespace Vera.Adapters.Desktop;

/// <summary>The app's window as a picture, for recording steps (#160).</summary>
internal interface IPictureWindow
{
    /// <summary>Whether the app is what the mouse is on at the point, inside the part of the window VERA reads.</summary>
    bool IsAt(int x, int y);

    /// <summary>Why VERA can't see what is at the point though it is the app's, to tell the tester; null when it isn't the app's.</summary>
    string? WhyUnseen(int x, int y) => null;

    /// <summary>The lines of text in the window now, in screen pixels, or null when the window can't be seen.</summary>
    /// <param name="taken">Called once the picture is taken, before its text is read: reading takes much longer, and the app can change meanwhile.</param>
    Task<IReadOnlyList<ScreenText>?> ReadAsync(Action taken);
}

/// <summary>A spot the tester clicked, named as <see cref="PictureText.At"/> does.</summary>
/// <param name="Around">The texts it was named from.</param>
internal sealed record PictureSpot(string Role, string Name, int X, int Y, IReadOnlyList<PictureText.Piece>? Around = null);

/// <summary>
/// What the tester clicks and types in an app VERA can only see (#160), e.g. inside Remote Desktop: from readings of its text, without the AI model.
/// Typed text counts as visible only if it newly appeared on the screen, in the field, since the typing began. Passwords show as dots, so they never do;
/// one the app does show (an eye icon) is never used as a name either.
/// </summary>
/// <param name="now">The clock the events' times come from.</param>
internal sealed partial class PictureElements(IPictureWindow window, Func<long> now) : IRecordedElements<PictureSpot>
{
    // How long the app gets to react to a click or a key before a look counts, and how old the last look may get while the pointer moves.
    private const long ReactMilliseconds = 150;
    private const long OldMilliseconds = 500;

    // In heights of the text: how far a next line's start may be to the side, and how far it may be under the last one.
    private const double NextLineSide = 1;
    private const double NextLineUnder = 2;

    // The shortest word that is still told apart from others when the text cursor changed its end, or as a part of another text.
    private const int CursorWord = 3;

    // In memory only: texts that may be passwords, with the last reading before each: what was on the screen by then gives nothing away.
    // And the typed texts that did show: with "admin" as the user name and the password, the user name must not give the password away.
    private readonly List<(string Text, int Before)> _secrets = [];
    private readonly HashSet<string> _shown = new(StringComparer.OrdinalIgnoreCase);

    // Every text seen, and the number of the first reading that had it.
    private readonly Dictionary<string, int> _seen = new(StringComparer.OrdinalIgnoreCase);

    // The last reading, and the last one of a window that could be seen.
    private Reading? _last;
    private Reading? _lastSeen;
    private int _readings;
    private long _changed = long.MinValue;

    // The screen as the typing began, and every reading since.
    private Reading? _before;
    private readonly List<Reading> _since = [];
    private bool _typing;

    // Where the last typed text shows.
    private ScreenRect? _lastText;

    public bool TypesFromKeys => true;

    public PictureSpot? At(int x, int y) => SpotAt(x, y, Read());

    public PictureSpot? At(int x, int y, long time) => SpotAt(x, y, _last is { } last && IsCurrent(last) && last.Taken <= time ? last : Read());

    public bool IsOver(int x, int y) => window.IsAt(x, y);

    public string? WhyUnseen(int x, int y) => window.WhyUnseen(x, y);

    public void Look()
    {
        if (_last is not { } last
            || (!IsCurrent(last) && now() - _changed >= ReactMilliseconds)
            || now() - last.Done > OldMilliseconds)
        {
            Read();
        }
    }

    public void Changed(long time) => _changed = time;

    public bool NeedsNext(PictureSpot element) => element.Role == PictureText.IconNear;

    public void TypingStarts()
    {
        _before = _last is { } last && IsCurrent(last) ? last : Read();
        _since.Clear();
        _typing = true;
    }

    public TypedInto Typed(PictureSpot? clicked, string text)
    {
        var words = Words().Matches(text).Select(m => m.Value).ToArray();
        var key = string.Join(' ', words);

        ScreenRect? place = null;
        if (words.Length > 0 && !_secrets.Exists(s => s.Text.Equals(key, StringComparison.OrdinalIgnoreCase)))
        {
            place = _since.Select(r => NewPlace(r, words, key, clicked)).FirstOrDefault(p => p is not null) ?? NewPlace(Read(), words, key, clicked);
        }

        var (role, name) = NameOf(clicked, place, key);
        var hidden = place is null || PasswordWords.Mentions(name) || IsOnPassword(clicked) || IsInPasswordField(_before!.Pieces, place);
        var last = clicked is null ? _lastText : null;
        if (hidden && words.Length > 0)
        {
            _secrets.Add((key, _before?.Number ?? 0));
        }

        (_before, _typing, _lastText) = (null, false, hidden ? null : place);
        _since.Clear();
        if (place is null || hidden)
        {
            return new TypedInto(role, name, TypedAs.Hidden);
        }

        _shown.Add(key);
        return new TypedInto(role, name, last is not null && IsUnder(last, place) ? TypedAs.NextLine : TypedAs.Visible);
    }

    public PictureSpot? FocusedTextField() => null;

    public string Role(PictureSpot element) => Named(element).Role;

    public string Name(PictureSpot element) => Named(element).Name;

    public bool IsPassword(PictureSpot element) => false;

    public bool IsTextArea(PictureSpot element) => false;

    public string? Text(PictureSpot element) => null;

    public bool HasSubmenu(PictureSpot element) => false;

    // A read before the app could react may show what was there before the last click or key, e.g. no menu yet.
    private bool IsCurrent(Reading reading) => _changed == long.MinValue || reading.Started >= _changed + ReactMilliseconds;

    // The recorder handles one event at a time on its own task and the hooks have their own thread, so waiting here holds up nothing else.
    private Reading Read()
    {
        var started = now();
        long? taken = null;
        var lines = window.ReadAsync(() => taken = now()).GetAwaiter().GetResult();
        var done = now();
        var reading = new Reading(++_readings, started, taken ?? done, done, lines, PictureText.Pieces(lines ?? []));
        FindSecrets(reading);
        _last = reading;
        if (_typing)
        {
            _since.Add(reading);
        }

        return reading;
    }

    // A text that newly shows in a password's field is the password, also one that was pasted or filled in: VERA saw no keys then.
    private void FindSecrets(Reading reading)
    {
        if (reading.Lines is null)
        {
            return;
        }

        var added = reading.Pieces.Where(p => _seen.TryAdd(p.Text, reading.Number)).ToList();
        if (_lastSeen is { } last && last.Pieces.Exists(p => PasswordWords.Mentions(p.Text) || IsSecret(p.Text)))
        {
            foreach (var piece in added.Where(p => !PasswordWords.Mentions(p.Text) && IsInPasswordField(last.Pieces, p.Bounds, reading)))
            {
                _secrets.Add((piece.Text, last.Number));
            }
        }

        _lastSeen = reading;
    }

    // Whether the place is where a password goes: on its placeholder or on a shown password, or right of or under a label about one.
    // A label counts only if it is still there in "after": another page can have anything in its place.
    private bool IsInPasswordField(List<PictureText.Piece> before, ScreenRect place, Reading? after = null)
    {
        if (before.Exists(p => Overlap(p.Bounds, place) && (PasswordWords.Mentions(p.Text) || IsSecret(p.Text))))
        {
            return true;
        }

        // An icon in the field, e.g. a lock, can be read as a letter: that is no label.
        var label = PictureText.Label(before.FindAll(p => p.Text.Length > 1), place.X, place.Y + (place.Height / 2));
        return label is { } l && PasswordWords.Mentions(l.Text.Text) && (after is null || IsStillThere(l.Text, after));
    }

    // OCR can get letters wrong, so a text like a secret counts too.
    private bool IsSecret(string text) =>
        _secrets.Exists(s => IsLike(s.Text, text) && !(_seen.TryGetValue(text, out var first) && first <= s.Before));

    private static bool IsLike(string secret, string text)
    {
        var (a, b) = (Squeeze(secret), Squeeze(text));
        return a == b
            || (a.Length >= CursorWord && b.Contains(a, StringComparison.Ordinal))
            || (b.Length >= CursorWord && b.Length * 2 >= a.Length && a.Contains(b, StringComparison.Ordinal))
            || (a.Length >= CursorWord && Math.Abs(a.Length - b.Length) <= a.Length / 3 && Changes(a, b) <= a.Length / 3);
    }

    private static string Squeeze(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    // How many letters must be changed, added or left out to turn one text into the other.
    private static int Changes(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var change = diagonal + (a[i - 1] == b[j - 1] ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(change, Math.Min(row[j], row[j - 1]) + 1);
            }
        }

        return row[b.Length];
    }

    private PictureSpot? SpotAt(int x, int y, Reading reading)
    {
        if (!window.IsAt(x, y))
        {
            return null;
        }

        var (role, name) = PictureText.At(reading.Pieces, x, y);
        return new PictureSpot(role, name, x, y, reading.Pieces);
    }

    // Asked for when the step is written: only then is it known whether what was typed before the click may be a password.
    private (string Role, string Name) Named(PictureSpot spot)
    {
        if (!IsSecret(spot.Name))
        {
            return (spot.Role, spot.Name);
        }

        var others = (spot.Around ?? []).Where(p => !IsSecret(p.Text)).ToList();
        return spot.Role == PictureText.OnText ? PictureText.FieldLabel(others, spot.X, spot.Y) : PictureText.At(others, spot.X, spot.Y);
    }

    // A click on a text, e.g. a placeholder, says which field it is. The text nearest to a click in an empty field may be another field's label.
    private bool IsOnPassword(PictureSpot? clicked) =>
        clicked is { Role: PictureText.OnText } && (PasswordWords.Mentions(clicked.Name) || IsSecret(clicked.Name));

    // The field's label, from where the text shows: a click can open a dialog whose field has the focus already, or be right of the text that was in the field.
    // The labels come from before the typing, when the text itself wasn't there to be taken for one. Of the texts about a password, the shortest is
    // the label: an address or a title can have the word too.
    private (string Role, string Name) NameOf(PictureSpot? clicked, ScreenRect? place, string key)
    {
        var labels = Labels(key);
        if (place is not null)
        {
            return PictureText.FieldLabel(labels, place.X, place.Y + (place.Height / 2));
        }

        (string Role, string Name) label = clicked is null ? (PictureText.FieldNear, "") : PictureText.FieldLabel(labels, clicked.X, clicked.Y);
        return label.Name.Length > 0 ? label : (PictureText.FieldNear, labels.Select(p => p.Text).Where(PasswordWords.Mentions).MinBy(n => n.Length) ?? "");
    }

    // The texts from before the typing that can name a field: no shown password, nor the first letters when the app was faster than VERA.
    private List<PictureText.Piece> Labels(string key) =>
        _before is not { } before ? [] : before.Pieces.FindAll(p =>
            !IsSecret(p.Text) && !(_seen[p.Text] == before.Number && key.StartsWith(p.Text, StringComparison.OrdinalIgnoreCase)));

    private static bool OnRow(PictureSpot spot, ScreenRect place) => spot.Y >= place.Y - place.Height && spot.Y <= place.Y + (2 * place.Height);

    // Where the text shows in the reading and didn't before the typing, or null. In several new places (a search box and its results),
    // the clicked row is where it was typed, then the one with the same capitals.
    private ScreenRect? NewPlace(Reading reading, string[] words, string key, PictureSpot? clicked)
    {
        if (reading.Lines is not { } lines || _before is not { Lines: { } before })
        {
            return null;
        }

        var old = Places(before, words, clicked);
        var places = Places(lines, words, clicked);

        // Typed there before and read with a wrong letter as this typing began: it isn't new.
        places.RemoveAll(p => _shown.Contains(key) && !old.Exists(o => Overlap(o.Place, p.Place))
            && _before.Pieces.Exists(b => Overlap(b.Bounds, p.Place) && IsLike(key, b.Text)));
        var labels = Labels(key);
        return places.Count <= old.Count ? null : places
            .Where(p => !p.IsPart && IsSameField(labels, p.Place, reading))
            .OrderBy(p => old.Exists(o => Overlap(o.Place, p.Place)))
            .ThenByDescending(p => clicked is not null && OnRow(clicked, p.Place))
            .ThenByDescending(p => p.SameCapitals)
            .Select(p => p.Place)
            .FirstOrDefault();
    }

    // Enter or a click can bring another page before VERA looks, with the same word on it ("Welcome"): there the field's label is gone.
    private static bool IsSameField(List<PictureText.Piece> labels, ScreenRect place, Reading reading)
    {
        var (x, y) = (place.X, place.Y + (place.Height / 2));
        var name = PictureText.FieldLabel(labels, x, y).Name;
        return name.Length == 0
            || labels.Exists(p => p.Text == name && (Overlap(p.Bounds, place) || IsStillThere(p, reading)));
    }

    private static bool IsStillThere(PictureText.Piece piece, Reading reading) =>
        reading.Pieces.Exists(p => Overlap(p.Bounds, piece.Bounds) && IsLike(piece.Text, p.Text));

    // Where the words are, one after the other. They are a part of a text ("Wrong password") when a word next to them is new too.
    private List<(ScreenRect Place, bool SameCapitals, bool IsPart)> Places(IReadOnlyList<ScreenText> lines, string[] words, PictureSpot? clicked)
    {
        var places = new List<(ScreenRect Place, bool SameCapitals, bool IsPart)>();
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
                if (Same(words, read) || (clicked is not null && OnRow(clicked, place) && !IsEarlier(read)))
                {
                    var isPart = (i > 0 && IsNewNextTo(place, line, shown[i - 1]))
                        || (i + words.Length < shown.Count && IsNewNextTo(place, line, shown[i + words.Length]));
                    places.Add((place, words.SequenceEqual(read), isPart));
                }
            }
        }

        return places;
    }

    // A single letter may be an icon, e.g. the cross that clears a search box.
    private bool IsNewNextTo(ScreenRect place, ScreenText line, Match word)
    {
        var next = PictureText.PlaceOf(line, word.Index, word.Index + word.Length);
        var gap = Math.Max(next.X - (place.X + place.Width), place.X - (next.X + next.Width));
        return word.Length > 1
            && gap <= PictureText.WordGap * line.Bounds.Height
            && _before?.Pieces.Exists(p => Overlap(p.Bounds, next) && p.Text.Contains(word.Value, StringComparison.OrdinalIgnoreCase)) != true;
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
    private bool IsEarlier(string[] read) => _shown.Any(s => IsRead(s, read)) || _secrets.Exists(s => IsRead(s.Text, read));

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

    /// <summary>The window's text, and when reading it began, had the picture and ended. No lines: the window couldn't be seen.</summary>
    private sealed record Reading(int Number, long Started, long Taken, long Done, IReadOnlyList<ScreenText>? Lines, List<PictureText.Piece> Pieces);
}
