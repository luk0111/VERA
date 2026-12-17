using System.Security.Cryptography;

using Vera.Core;
using Vera.Vision;

namespace Vera.Adapters.Desktop;

/// <summary>
/// The latest elements found in each window's picture, so an unchanged window isn't sent to the model again,
/// e.g. by the next adapter a chat or a step run makes. Keeps one reading per window. Safe to use from several threads.
/// With a reading it keeps the model's answers about that picture, found (see <see cref="AddLocated"/> and <see cref="AddDrawn"/>) or not there (see <see cref="AddNotThere"/>), and drops them with it.
/// A reading the model listed is reused for a picture that is almost the same, but "not there" only for the very same picture: a small icon that appeared must be asked about.
/// A reading of lines read with OCR, and the answers about it, only for the very same picture: "Total: 41" and "Total: 42" are almost the same picture,
/// and so are a window with and without a small icon. Reading the text again is quick and needs no model.
/// </summary>
public sealed class VisionReadingCache
{
    private readonly Lock _lock = new();
    // Exact: the reading is reused only for the very same picture.
    private readonly Dictionary<nint, (ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements, long Reading, bool Exact)> _readings = [];

    // Where the words of each line read with OCR are, by the line's number, for each window's current reading. Replaced or forgotten with the reading.
    private readonly Dictionary<nint, IReadOnlyDictionary<int, IReadOnlyList<TextPiece>>> _words = [];

    // The model's answers on each window's current reading, by question: the element, or null with why it isn't there and a hash of the picture it was asked on.
    // Replaced or forgotten with the reading.
    private readonly Dictionary<nint, Dictionary<string, (UiElement? Element, string Reason, string? Picture)>> _located = [];

    // Numbers the readings, so an answer is only kept for, and given about, the reading it was asked on.
    private long _lastReading;

    /// <summary>
    /// The elements read for <paramref name="window"/> when it was at <paramref name="bounds"/> and looked almost like <paramref name="png"/>,
    /// or exactly like it for a reading kept as exact (see <see cref="Put"/>).
    /// </summary>
    /// <param name="threshold">How different the pictures may be, as in <see cref="ScreenSimilarity.AlmostSame"/>.</param>
    /// <param name="reading">Which reading it is, for <see cref="AddLocated"/>, <see cref="AddNotThere"/> and <see cref="TryGetLocated"/>.</param>
    public bool TryGet(nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, double threshold, out IReadOnlyList<UiElement> elements, out long reading)
    {
        (ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements, long Reading, bool Exact) kept;
        bool found;
        lock (_lock)
        {
            found = _readings.TryGetValue(window, out kept);
        }

        // Compared outside the lock: decoding two pictures takes a while.
        var same = found && kept.Bounds == bounds
            && (kept.Exact ? kept.Png.Span.SequenceEqual(png.Span) : ScreenSimilarity.AlmostSame(kept.Png, png, threshold));
        elements = same ? kept.Elements : [];
        reading = same ? kept.Reading : 0;
        return same;
    }

    /// <summary>Drops every reading, so each window is sent to the model again, e.g. after the tester asks to read it again or picks another model.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _readings.Clear();
            _located.Clear();
            _words.Clear();
        }
    }

    /// <summary>Keeps the elements read for the window, in place of its earlier reading.</summary>
    /// <param name="words">Where the words of its lines of text are, by the line's number; none when null.</param>
    /// <param name="exact">Reuse the reading only for the very same picture, e.g. lines read with OCR.</param>
    /// <returns>Which reading it is, as <see cref="TryGet"/> gives it.</returns>
    public long Put(
        nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, IReadOnlyList<UiElement> elements, IReadOnlyDictionary<int, IReadOnlyList<TextPiece>>? words = null, bool exact = false)
    {
        lock (_lock)
        {
            var reading = ++_lastReading;
            _readings[window] = (bounds, png, elements, reading, exact);
            _located.Remove(window);
            _words[window] = words ?? new Dictionary<int, IReadOnlyList<TextPiece>>();
            return reading;
        }
    }

    /// <summary>Whether the window's reading <paramref name="reading"/> was kept as exact (see <see cref="Put"/>); false for another reading.</summary>
    public bool IsExact(nint window, long reading)
    {
        lock (_lock)
        {
            return _readings.TryGetValue(window, out var kept) && kept.Reading == reading && kept.Exact;
        }
    }

    /// <summary>Where the words of the lines of the window's reading <paramref name="reading"/> are, as given to <see cref="Put"/>; empty for another reading.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> WordsOf(nint window, long reading)
    {
        lock (_lock)
        {
            return _readings.TryGetValue(window, out var kept) && kept.Reading == reading && _words.TryGetValue(window, out var words)
                ? words
                : new Dictionary<int, IReadOnlyList<TextPiece>>();
        }
    }

    /// <summary>
    /// Keeps the element the model located for the question <paramref name="key"/> on the window's reading, and adds it to that reading's elements,
    /// so the next reading of the unchanged window has it too. Does nothing when the window's reading is no longer <paramref name="reading"/>.
    /// </summary>
    /// <param name="reading">The reading the question was asked on, as <see cref="TryGet"/> or <see cref="Put"/> gave it.</param>
    /// <param name="key">The question, e.g. <c>Act|False|the Save button</c>.</param>
    public void AddLocated(nint window, long reading, string key, UiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        lock (_lock)
        {
            if (!_readings.TryGetValue(window, out var kept) || kept.Reading != reading)
            {
                return;
            }

            if (!kept.Elements.Contains(element))
            {
                _readings[window] = kept with { Elements = [.. kept.Elements, element] };
            }

            Answers(window)[key] = (element, "", null);
        }
    }

    /// <summary>
    /// Keeps a box the model drew for the question <paramref name="key"/> on the window's reading, numbered after every element of that reading
    /// and of <paramref name="taken"/>, so two adapters on the same reading never give two boxes one number.
    /// </summary>
    /// <param name="element">The box; its number is replaced.</param>
    /// <param name="taken">The numbers the asking adapter already uses, e.g. for a box it put back.</param>
    /// <returns>
    /// The box numbered, and the reading's elements with it; when the window's reading is no longer <paramref name="reading"/>, the box numbered after
    /// <paramref name="taken"/> alone, not kept, and no elements.
    /// </returns>
    /// <inheritdoc cref="AddLocated" path="/param"/>
    public (UiElement Element, IReadOnlyList<UiElement>? Elements) AddDrawn(nint window, long reading, string key, UiElement element, IEnumerable<int> taken)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(taken);
        var next = taken.Select(id => id + 1).DefaultIfEmpty(0).Max();
        lock (_lock)
        {
            if (!_readings.TryGetValue(window, out var kept) || kept.Reading != reading)
            {
                return (element with { Id = next }, null);
            }

            var numbered = element with { Id = Math.Max(next, kept.Elements.Select(e => e.Id + 1).DefaultIfEmpty(0).Max()) };
            IReadOnlyList<UiElement> elements = [.. kept.Elements, numbered];
            _readings[window] = kept with { Elements = elements };
            Answers(window)[key] = (numbered, "", null);
            return (numbered, elements);
        }
    }

    /// <summary>
    /// Keeps that the model said the element asked for with <paramref name="key"/> is not on the window's reading, and why,
    /// so the unchanged window isn't asked about it again. Does nothing when the window's reading is no longer <paramref name="reading"/>.
    /// </summary>
    /// <param name="png">The picture the model was asked on: the answer is given again only for this very picture.</param>
    /// <inheritdoc cref="AddLocated" path="/param"/>
    public void AddNotThere(nint window, long reading, string key, string reason, ReadOnlyMemory<byte> png)
    {
        ArgumentNullException.ThrowIfNull(reason);
        var picture = Hash(png);
        lock (_lock)
        {
            if (_readings.TryGetValue(window, out var kept) && kept.Reading == reading)
            {
                Answers(window)[key] = (null, reason, picture);
            }
        }
    }

    /// <summary>
    /// The model's answer to the question <paramref name="key"/> on the window's reading <paramref name="reading"/>: the element, or null and why it isn't there.
    /// "Not there" counts only on the very picture it was asked on.
    /// </summary>
    /// <param name="png">The picture the answer is wanted for.</param>
    public bool TryGetLocated(nint window, long reading, string key, ReadOnlyMemory<byte> png, out UiElement? element, out string reason)
    {
        var picture = Hash(png);
        lock (_lock)
        {
            if (_readings.TryGetValue(window, out var kept) && kept.Reading == reading
                && _located.TryGetValue(window, out var answers) && answers.TryGetValue(key, out var answer)
                && (answer.Element is not null || answer.Picture == picture))
            {
                (element, reason) = (answer.Element, answer.Reason);
                return true;
            }
        }

        element = null;
        reason = "";
        return false;
    }

    // Screenshots of the same pixels encode to the same bytes.
    private static string Hash(ReadOnlyMemory<byte> png) => Convert.ToHexString(SHA256.HashData(png.Span));

    private Dictionary<string, (UiElement? Element, string Reason, string? Picture)> Answers(nint window)
    {
        if (!_located.TryGetValue(window, out var answers))
        {
            answers = new Dictionary<string, (UiElement? Element, string Reason, string? Picture)>(StringComparer.Ordinal);
            _located[window] = answers;
        }

        return answers;
    }
}
