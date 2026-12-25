using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// A later reading of the page the model was asked about, read with OCR: the window is as big, and the same lines are at about the same places in it.
/// The numbers in a line may have changed (a clock, a total), but not where it is. So what the model picked is most likely still there, but not for sure:
/// rows that differ only in their numbers look the same after they are scrolled or sorted.
/// </summary>
internal sealed class SamePage
{
    // How far a line may seem to move between two readings of the same page: this many pixels, or this part of its height. Rows are further apart.
    private const int Jitter = 4;
    private const int PartOfHeight = 3;

    private readonly List<(UiElement Then, UiElement Now)> _lines;

    private SamePage(List<(UiElement Then, UiElement Now)> lines, IReadOnlyList<ScreenText> texts) => (_lines, Texts) = (lines, texts);

    /// <summary>
    /// What the lines say now, where they were when the model was asked, moved with the window. So a box the model drew holds the same lines,
    /// also when one got wider or moved a little over the box's edge. A cursor is where it is now.
    /// </summary>
    public IReadOnlyList<ScreenText> Texts { get; }

    /// <summary>Null when the page changed: another size, a line that came, went, moved or has other words.</summary>
    public static SamePage? Of(ScreenState then, ScreenState now)
    {
        ArgumentNullException.ThrowIfNull(then);
        ArgumentNullException.ThrowIfNull(now);
        if (then.Elements is not [{ Id: 0, Bounds: var was }, ..] || now.Elements is not [{ Id: 0, Bounds: var window }, ..]
            || (was.Width, was.Height) != (window.Width, window.Height))
        {
            return null;
        }

        ScreenRect Moved(ScreenRect box) => box with { X = box.X + window.X - was.X, Y = box.Y + window.Y - was.Y };

        return Pairs(then.Elements.Where(IsLine), now.Elements.Where(IsLine), e => e.Name, e => e.Bounds, Moved) is { } lines
            && Pairs(then.Texts, now.Texts, t => t.Text, t => t.Bounds, Moved) is { } texts
                ? new SamePage(lines, [.. texts.Select(t => t.Now with { Bounds = Moved(t.Then.Bounds) }), .. now.Texts.Where(t => IsCursor(t.Text))])
                : null;
    }

    /// <summary>The line the model picked, as it is read now.</summary>
    public UiElement? Line(UiElement picked) => _lines.Find(l => l.Then.Id == picked.Id).Now;

    private static bool IsLine(UiElement element) => element.Role == VisionRoles.ReadText;

    // Each line with the one it is now, null when they aren't the same lines. The order doesn't count: two lines of a row can be read in either.
    private static List<(T Then, T Now)>? Pairs<T>(IEnumerable<T> then, IEnumerable<T> now, Func<T, string> text, Func<T, ScreenRect> place, Func<ScreenRect, ScreenRect> moved)
        where T : class
    {
        var left = now.Where(l => !IsCursor(text(l))).ToList();
        var pairs = new List<(T, T)>();
        foreach (var line in then.Where(l => !IsCursor(text(l))))
        {
            var was = moved(place(line));
            var same = left.Where(l => Words(text(l)) == Words(text(line)) && IsAboutAt(was, place(l))).MinBy(l => Math.Abs(Middle(place(l)) - Middle(was)));
            if (same is null)
            {
                return null;
            }

            left.Remove(same);
            pairs.Add((line, same));
        }

        return left.Count == 0 ? pairs : null;
    }

    // A blinking text cursor can be read as "|", alone or at the end of what is typed.
    internal static bool IsCursor(string text) => text.Trim() == "|";

    private static string Words(string text) => new string([.. text.Where(c => !char.IsDigit(c) && c != '|')]).Trim();

    // A line whose number got longer keeps its left end, its right end or its middle.
    private static bool IsAboutAt(ScreenRect was, ScreenRect now)
    {
        var most = Math.Max(Jitter, Math.Min(was.Height, now.Height) / PartOfHeight);
        bool Near(double a, double b) => Math.Abs(a - b) <= most;

        return Near(Middle(was), Middle(now))
            && (Near(was.X, now.X) || Near(was.X + was.Width, now.X + now.Width) || Near(was.X + (was.Width / 2.0), now.X + (now.Width / 2.0)));
    }

    private static double Middle(ScreenRect line) => line.Y + (line.Height / 2.0);
}
