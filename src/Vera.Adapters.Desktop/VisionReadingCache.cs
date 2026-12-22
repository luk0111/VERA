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
    // Exact: the reading is reused only for the very same picture. Words: where the words of each line read with OCR are, by the line's number.
    private readonly Dictionary<nint, Kept> _readings = [];

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> NoWords = new Dictionary<int, IReadOnlyList<TextPiece>>();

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
    public bool TryGet(nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, double threshold, out IReadOnlyList<UiElement> elements, out long reading) =>
        TryGet(window, bounds, png, threshold, out elements, out reading, out _, out _);

    /// <summary>
    /// As the other <see cref="TryGet(nint, ScreenRect, ReadOnlyMemory{byte}, double, out IReadOnlyList{UiElement}, out long)"/>, with what was kept with that reading,
    /// from the same look: another adapter may put a new reading for the window right after.
    /// </summary>
    /// <param name="words">Where the words of its lines are, as given to <see cref="Put"/>; empty when not found.</param>
    /// <param name="exact">Whether it was kept as exact (see <see cref="Put"/>); false when not found.</param>
    public bool TryGet(
        nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, double threshold, out IReadOnlyList<UiElement> elements, out long reading,
        out IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> words, out bool exact)
    {
        Kept? kept;
        bool found;
        lock (_lock)
        {
            found = _readings.TryGetValue(window, out kept);
        }

        // Compared outside the lock: decoding two pictures takes a while.
        var same = found && kept!.Bounds == bounds
            && (kept.Exact ? kept.Png.Span.SequenceEqual(png.Span) : ScreenSimilarity.AlmostSame(kept.Png, png, threshold));
        elements = same ? kept!.Elements : [];
        reading = same ? kept!.Reading : 0;
        words = same ? kept!.Words : NoWords;
        exact = same && kept!.Exact;
        return same;
    }

    /// <summary>Drops every reading, so each window is sent to the model again, e.g. after the tester asks to read it again or picks another model.</summary>
    public void Forget()
    {
        lock (_lock)
        {
            _readings.Clear();
            _located.Clear();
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
            _readings[window] = new Kept(bounds, png, elements, reading, exact, words ?? NoWords);
            _located.Remove(window);
            return reading;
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
        var next = After(taken);
        lock (_lock)
        {
            if (!_readings.TryGetValue(window, out var kept) || kept.Reading != reading)
            {
                return (element with { Id = next }, null);
            }

            var numbered = element with { Id = Next(kept, next) };
            IReadOnlyList<UiElement> elements = [.. kept.Elements, numbered];
            _readings[window] = kept with { Elements = elements, Reserved = numbered.Id };
            Answers(window)[key] = (numbered, "", null);
            return (numbered, elements);
        }
    }

    /// <summary>
    /// A number for an element only the asking adapter keeps, e.g. a part of a line or a box put back without the model, numbered like <see cref="AddDrawn"/>
    /// and kept from every box drawn later on the window's reading, so no other adapter gives one of those its number.
    /// </summary>
    /// <returns>The number; when the window's reading is no longer <paramref name="reading"/>, the number after <paramref name="taken"/> alone.</returns>
    /// <inheritdoc cref="AddDrawn" path="/param[@name='taken']"/>
    /// <inheritdoc cref="AddLocated" path="/param[@name='reading']"/>
    public int Reserve(nint window, long reading, IEnumerable<int> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var next = After(taken);
        lock (_lock)
        {
            if (!_readings.TryGetValue(window, out var kept) || kept.Reading != reading)
            {
                return next;
            }

            var number = Next(kept, next);
            _readings[window] = kept with { Reserved = number };
            return number;
        }
    }

    private static int After(IEnumerable<int> taken) => taken.Select(id => id + 1).DefaultIfEmpty(0).Max();

    // After the reading's elements and every number given out on it.
    private static int Next(Kept kept, int next) => Math.Max(Math.Max(next, kept.Reserved + 1), After(kept.Elements.Select(e => e.Id)));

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

    // Reserved: the highest number given out on the reading, by AddDrawn or Reserve; -1 for none.
    private sealed record Kept(
        ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements, long Reading, bool Exact, IReadOnlyDictionary<int, IReadOnlyList<TextPiece>> Words,
        int Reserved = -1);
}
