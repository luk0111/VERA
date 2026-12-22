using Vera.Core;
using Vera.Knowledge;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Finds the main place to write in a window, such as an editor's page or a chat's message box, without asking the model.
/// The kind of app is only a hint, since any web page chooses its own title: when more than one place could be meant, there is no answer and the model is asked.
/// </summary>
internal static class MainPlaceFinder
{
    /// <summary>The main place to write; null when the app has none that VERA knows, or when it isn't clear which one it is.</summary>
    /// <param name="elements">A reading, with the window as its first element.</param>
    public static UiElement? Find(IReadOnlyList<UiElement> elements, AppKind app, UiKnowledge knowledge)
    {
        if (app.Writes is not { } writes || elements is not [{ Id: 0, Bounds: var window }, ..])
        {
            return null;
        }

        var places = elements
            .Where(e => e.Id >= 1 && e.IsEnabled && knowledge.KindOf(e.Role)?.TakesText == true
                && IsIn(e.Bounds, window, writes.Part) && !IsWebPage(e, elements))
            .OrderByDescending(e => Area(e.Bounds))
            .ToList();
        if (places is not [var biggest, .. var others] || (others is [var next, ..] && Area(biggest.Bounds) < 2 * Area(next.Bounds)))
        {
            return null;
        }

        return MayBePassword(biggest) || (writes.Part == WindowPart.Any && IsOneLine(biggest.Bounds, window)) ? null : biggest;
    }

    /// <summary>Whether an element is in a part of the window. Counted from the window, which can be anywhere, also left of the main monitor.</summary>
    public static bool IsIn(ScreenRect element, ScreenRect window, WindowPart part) => part switch
    {
        WindowPart.Middle => Holds(element, Middle(window)),
        WindowPart.Bottom => Middle(element).Y >= window.Y + (window.Height * 2 / 3.0),
        _ => true,
    };

    // A web page is a "Document" too, as Notepad's page is, but it has controls in it, or its address as value. The lines of text VERA read don't count: a page to write on has them too.
    private static bool IsWebPage(UiElement place, IReadOnlyList<UiElement> elements) =>
        place.Role == "Document"
        && (IsAddress(place.Value)
            || elements.Any(e => e.Id >= 1 && e.Id != place.Id && !TextLines.Is(e) && e.Role != VisionRoles.ReadText && Holds(place.Bounds, Middle(e.Bounds))));

    private static bool IsAddress(string? value) =>
        value is not null && value.Contains("://", StringComparison.Ordinal) && !value.Any(char.IsWhiteSpace);

    // The adapters list a password field as any other, but never read what is in it. So a field is one by its name, or may be one when it has no value.
    private static bool MayBePassword(UiElement place) =>
        place.Role != "Document" && (PasswordWords.Mentions(place.Name) || (place.Source == ElementSource.UiTree && place.Value is null));

    // When the place can be anywhere in the window, only its size tells an email's body from the search field, which may be the only field there.
    private static bool IsOneLine(ScreenRect place, ScreenRect window) => place.Height * 10L < window.Height;

    private static long Area(ScreenRect r) => (long)r.Width * r.Height;

    private static (double X, double Y) Middle(ScreenRect r) => (r.X + (r.Width / 2.0), r.Y + (r.Height / 2.0));

    // The right and bottom edges are outside the box.
    private static bool Holds(ScreenRect r, (double X, double Y) p) => p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height;
}
