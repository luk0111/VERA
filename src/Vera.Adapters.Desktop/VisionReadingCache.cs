using System.Diagnostics.CodeAnalysis;

using Vera.Core;
using Vera.Vision;

namespace Vera.Adapters.Desktop;

/// <summary>
/// The latest elements found in each window's picture, so an unchanged window isn't sent to the model again,
/// e.g. by the next adapter a chat or a step run makes. Keeps one reading per window. Safe to use from several threads.
/// With a reading it keeps the elements the model located on that picture (see <see cref="AddLocated"/>), and drops them with it.
/// </summary>
public sealed class VisionReadingCache
{
    private readonly Lock _lock = new();
    private readonly Dictionary<nint, (ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements)> _readings = [];

    // The elements located on each window's current reading, by question; replaced or forgotten with the reading.
    private readonly Dictionary<nint, Dictionary<string, UiElement>> _located = [];

    /// <summary>The elements read for <paramref name="window"/> when it was at <paramref name="bounds"/> and looked almost like <paramref name="png"/>.</summary>
    /// <param name="threshold">How different the pictures may be, as in <see cref="ScreenSimilarity.AlmostSame"/>.</param>
    public bool TryGet(nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, double threshold, out IReadOnlyList<UiElement> elements)
    {
        (ScreenRect Bounds, ReadOnlyMemory<byte> Png, IReadOnlyList<UiElement> Elements) reading;
        bool found;
        lock (_lock)
        {
            found = _readings.TryGetValue(window, out reading);
        }

        // Compared outside the lock: decoding two pictures takes a while.
        var same = found && reading.Bounds == bounds && ScreenSimilarity.AlmostSame(reading.Png, png, threshold);
        elements = same ? reading.Elements : [];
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
    public void Put(nint window, ScreenRect bounds, ReadOnlyMemory<byte> png, IReadOnlyList<UiElement> elements)
    {
        lock (_lock)
        {
            _readings[window] = (bounds, png, elements);
            _located.Remove(window);
        }
    }

    /// <summary>
    /// Keeps the element the model located for the question <paramref name="key"/> on the window's current reading, and adds it to that reading's elements,
    /// so the next reading of the unchanged window has it too. Does nothing when the window has no reading.
    /// </summary>
    /// <param name="key">The question, e.g. <c>Act|False|the Save button</c>.</param>
    public void AddLocated(nint window, string key, UiElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        lock (_lock)
        {
            if (!_readings.TryGetValue(window, out var reading))
            {
                return;
            }

            if (!reading.Elements.Contains(element))
            {
                _readings[window] = reading with { Elements = [.. reading.Elements, element] };
            }

            if (!_located.TryGetValue(window, out var answers))
            {
                answers = new Dictionary<string, UiElement>(StringComparer.Ordinal);
                _located[window] = answers;
            }

            answers[key] = element;
        }
    }

    /// <summary>The element located for the question <paramref name="key"/> on the window's current reading.</summary>
    public bool TryGetLocated(nint window, string key, [MaybeNullWhen(false)] out UiElement element)
    {
        lock (_lock)
        {
            if (_located.TryGetValue(window, out var answers) && answers.TryGetValue(key, out var found))
            {
                element = found;
                return true;
            }
        }

        element = null;
        return false;
    }
}
