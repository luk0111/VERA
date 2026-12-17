using System.Text.RegularExpressions;

using Vera.Core;
using Vera.Reporting;

namespace Vera.Application;

/// <summary>
/// The saved secrets VERA typed while it runs, and where. A field shows what was typed into it, and an app may show it elsewhere
/// (e.g. "Signed in as …"), so every later reading of the app would carry the real value to the model, a message or a screenshot.
/// <see cref="Hide"/> takes it out of a reading before anything sees it. One trail is shared by steps runs, Find and the chat,
/// for as long as VERA runs. Kept in memory only, never logged or saved.
/// </summary>
public sealed class SecretTrail
{
    /// <summary>Shorter values are too common to hide everywhere ("12" in "2012"); they are still hidden in the field they went into.</summary>
    internal const int MinLengthAnywhere = 3;

    /// <summary>From this length a value is hidden even inside a longer word, e.g. "s3cret" in "s3cret123". Shorter ones only as a whole word.</summary>
    internal const int MinLengthInsideWords = 6;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private readonly Lock _lock = new();
    private readonly HashSet<string> _values = new(StringComparer.Ordinal);
    private readonly List<(int ProcessId, UiElement Field, ScreenRect? Window, ScreenRect? Cover)> _fields = [];

    /// <summary>Remembers the secret values going into a field of an app, before they are typed.</summary>
    /// <param name="window">The app's window in the reading the field came from, so <see cref="FieldsInWindow"/> can find the field on a later picture.</param>
    /// <param name="cover">What to paint over on a later picture, in the same place as the field's box, when it is more than that box; the field's box when null.</param>
    internal void Typed(int processId, UiElement field, IEnumerable<string> values, ScreenRect? window = null, ScreenRect? cover = null)
    {
        lock (_lock)
        {
            RemoveField(processId, field);
            _fields.Add((processId, field, window, cover));
            _values.UnionWith(values.Where(v => v.Length > 0));
        }
    }

    /// <summary>Text without a secret went into the field, so its text can be read again. The values stay hidden elsewhere.</summary>
    internal void Forget(int processId, UiElement field)
    {
        lock (_lock)
        {
            RemoveField(processId, field);
        }
    }

    /// <summary>
    /// The boxes of the app's fields a secret was typed into (or the row given to cover with one), in pixels of a picture of its window (0, 0 is the window's corner).
    /// The field moves with the window, so this holds while the window keeps its size and layout. Fields typed without a known window are left out.
    /// </summary>
    /// <param name="windowSize">The window's size now (width, height); fields typed into a window of another size are left out, since the layout moved.</param>
    internal IReadOnlyList<ScreenRect> FieldsInWindow(int processId, (int Width, int Height)? windowSize = null)
    {
        lock (_lock)
        {
            return [.. _fields
                .Where(f => f.ProcessId == processId && f.Window is not null
                    && (windowSize is null || (f.Window.Width, f.Window.Height) == windowSize.Value))
                .Select(f => InWindow(f.Cover ?? f.Field.Bounds, f.Window!))];
        }
    }

    private static ScreenRect InWindow(ScreenRect box, ScreenRect window) => box with { X = box.X - window.X, Y = box.Y - window.Y };

    private void RemoveField(int processId, UiElement field) =>
        _fields.RemoveAll(f => f.ProcessId == processId && f.Field.Role == field.Role && f.Field.Name == field.Name && Locators.WithoutCount(f.Field) == Locators.WithoutCount(field));

    /// <summary>
    /// The reading with every typed secret replaced by <see cref="SecretPlaceholder.MaskText"/> in names, values and the title.
    /// A field a secret went into shows only <see cref="SecretPlaceholder.MaskText"/>. Both are painted over on the screenshot.
    /// In a picture reading (Pure Computer Vision) so is every field recorded for the app (<see cref="FieldsInWindow"/>) while the window
    /// keeps its size, whether or not the model found an element over it. The operating system's list is trusted to show a field that is still there.
    /// </summary>
    public ScreenState Hide(int processId, ScreenState screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        string[] values;
        UiElement[] fields;
        lock (_lock)
        {
            if (_values.Count == 0 && _fields.Count == 0)
            {
                return screen;
            }

            // Longest first, so a value that contains a shorter one is hidden whole.
            values = [.. _values.OrderByDescending(v => v.Length)];
            fields = [.. _fields.Where(f => f.ProcessId == processId).Select(f => f.Field)];
        }

        var typedInto = fields.Select(f => ElementFinder.Same(screen.Elements, f)).OfType<UiElement>().Select(e => e.Id).ToHashSet();
        var cover = new List<ScreenRect>();
        var elements = screen.Elements.Select(e =>
        {
            var inField = typedInto.Contains(e.Id);
            var hidden = e with
            {
                Name = Mask(e.Name, values),
                Value = e.Value is null ? null : inField && e.Value.Length > 0 ? SecretPlaceholder.MaskText : Mask(e.Value, values),
            };

            // Never the window itself: that would black out the whole screenshot.
            if (e.Id >= 1 && (hidden != e || inField))
            {
                cover.Add(e.Bounds);
            }

            return hidden;
        }).ToList();

        // The recorded fields too: in Pure Computer Vision the model may find no element over the field this time, yet the picture still shows it.
        if (screen.Elements.Count > 0 && screen.Elements[0].Source == ElementSource.Vision)
        {
            var window = screen.Elements[0].Bounds;
            cover.AddRange(FieldsInWindow(processId, (window.Width, window.Height)).Select(f => f with { X = f.X + window.X, Y = f.Y + window.Y }));
        }

        var png = cover.Count > 0 && !screen.ScreenshotPng.IsEmpty && screen.Elements.Count > 0
            ? ElementHighlight.Cover(screen.ScreenshotPng, screen.Elements[0].Bounds, cover)
            : screen.ScreenshotPng;
        return screen with { WindowTitle = Mask(screen.WindowTitle, values), Elements = elements, ScreenshotPng = png };
    }

    /// <summary>The text with every typed secret replaced by <see cref="SecretPlaceholder.MaskText"/>, as in <see cref="Hide"/>.</summary>
    internal string Mask(string text)
    {
        string[] values;
        lock (_lock)
        {
            values = [.. _values.OrderByDescending(v => v.Length)];
        }

        return Mask(text, values);
    }

    private static string Mask(string text, string[] values)
    {
        foreach (var value in values)
        {
            if (value.Length >= MinLengthInsideWords)
            {
                text = text.Replace(value, SecretPlaceholder.MaskText, StringComparison.Ordinal);
            }
            else if (value.Length >= MinLengthAnywhere && text.Contains(value, StringComparison.Ordinal))
            {
                text = Regex.Replace(
                    text, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(value)}(?![\p{{L}}\p{{N}}])", SecretPlaceholder.MaskText, RegexOptions.CultureInvariant, RegexTimeout);
            }
        }

        return text;
    }
}
