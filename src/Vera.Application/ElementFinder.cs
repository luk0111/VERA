using System.Text.RegularExpressions;

using Vera.Core;
using Vera.Llm;
using Vera.Vision.Detection;

namespace Vera.Application;

/// <summary>
/// Asks the model which element of a reading the tester means, e.g. <c>the search button</c>. Shared by Find and the steps runner,
/// so both find elements the same way. The model only points at an element; what to do with it is decided elsewhere.
/// </summary>
internal static partial class ElementFinder
{
    /// <summary>What a wrong answer costs, so what the model is warned about.</summary>
    public enum Care
    {
        /// <summary>To act on it: the closest thing is usually what the tester means.</summary>
        Act,

        /// <summary>To check that it's there: the closest thing would pass a test that failed.</summary>
        MustMatch,

        /// <summary>To check that it's gone: overlooking it would pass a test that failed.</summary>
        MustBeGone,
    }

    // Asked to click something, a model tends to pick the closest thing, e.g. a grey cat for "the picture with an orange cat".
    private const string MustMatch =
        ". Answer fail if it isn't on the screen, which is fine: don't pick the closest thing. Before answering click, check in the screenshot that the element really is what is asked for, its picture and its colour too";

    private const string MustBeGone =
        ". Answer fail only if it isn't anywhere on the screen. Look at the whole screenshot, also at the text inside rows and items: if it is still there, click it or the row or item that shows it";

    /// <summary>The model found an element that isn't in the adapter's latest reading, so VERA can't act on it.</summary>
    internal const string LostReason = "VERA lost the element it found. Try again.";

    internal const string NoElementsReason = "VERA can't see any buttons or fields in this window. Is it minimized?";

    /// <summary>What the model answered.</summary>
    /// <param name="Element">Null when the model found none.</param>
    /// <param name="Reason">The model's reason.</param>
    /// <param name="Compared">The places it compared first; null without a hint, or when it didn't say.</param>
    internal sealed record Answer(UiElement? Element, string Reason, ComparedPlaces? Compared = null);

    /// <summary>Asks which element of the list it is.</summary>
    /// <param name="hint">What more VERA can say about the element; the model then compares the places it could be.</param>
    /// <exception cref="ModelGaveUpException">The model said the task can't be done here, e.g. the page never loaded, or pointed at a spot instead of an element.</exception>
    /// <exception cref="UnreadableAnswerException">The model answered twice without a valid action.</exception>
    public static async Task<Answer> FindAsync(
        ILlmClient llm, ScreenState screen, AppTarget target, string what, CancellationToken ct, Care care = Care.Act, LocateHint? hint = null)
    {
        if (screen.Elements.Count <= 1)
        {
            return new Answer(null, NoElementsReason);
        }

        // "Has been clicked", not "is found": the model answers "done" once the expected result is on screen, and a visible element is already found.
        var element = Article().IsMatch(what) ? what : $"the {what}";
        var warning = care switch { Care.MustMatch => MustMatch, Care.MustBeGone => MustBeGone, _ => "" };
        // On lines of their own, after what the model is asked to do. The goal is not an instruction, so it goes beside them as data.
        var more = hint is null ? "" : $"\n{hint.Advice}";
        var task = new TestTask($"Click {element}{more}", $"{char.ToUpperInvariant(element[0])}{element[1..]} has been clicked{warning}", target, hint?.Goal)
        {
            Typing = hint?.Typing,
            Next = hint?.Next,
            Compare = hint is not null,
            Careful = hint?.Careful == true,
        };
        var action = await llm.DecideNextActionAsync(task, screen, [], ct).ConfigureAwait(false);

        // A field that already has the focus (e.g. Wikipedia's search field) looks clicked, so the model may answer "done" instead of pointing at it.
        if (action.Type is not (AgentActionType.Click or AgentActionType.Type or AgentActionType.Fail or AgentActionType.GiveUp))
        {
            task = task with
            {
                Description = $"Click {element}, even if it is already selected or focused{more}",
                ExpectedResult = $"{char.ToUpperInvariant(element[0])}{element[1..]} has been clicked one more time{warning}",
            };
            action = await llm.DecideNextActionAsync(task, screen, [], ct).ConfigureAwait(false);
        }

        // Giving up isn't "not there": a check must not fail, nor "is gone" pass, on it.
        if (action.Type == AgentActionType.GiveUp)
        {
            throw new ModelGaveUpException(action.Reason);
        }

        // A spot isn't "not there" either: the model saw something, but VERA can't tell which element it is.
        if (action.Type is AgentActionType.Click or AgentActionType.Type && action.Target is not ElementTarget)
        {
            throw ModelGaveUpException.PointedAtSpot(action.Reason);
        }

        var found = action.Type is AgentActionType.Click or AgentActionType.Type
            && action.Target is ElementTarget { Id: var id }
            ? screen.Elements.FirstOrDefault(e => e.Id > 0 && e.Id == id)
            : null;
        return new Answer(found, action.Reason, action.Compared);
    }

    /// <summary>
    /// Asks an adapter that reads the window with OCR where the element is: one question about it, not a list of every element.
    /// The element is null when the model says it isn't there. A box the model drew is added to <see cref="ILocatingAdapter.Latest"/>.
    /// </summary>
    /// <param name="wantsField">The step types into it: a field, not the label next to it.</param>
    /// <param name="hint">What more VERA can say about the element; null says nothing.</param>
    /// <exception cref="ModelGaveUpException">The model couldn't tell, which is different from "not there".</exception>
    public static async Task<Answer> LocateAsync(
        ILocatingAdapter adapter, string what, Care care, bool wantsField, CancellationToken ct, LocateHint? hint = null)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        var located = await (hint is null
            ? adapter.LocateAsync(what, ToLocate(care), wantsField, ct)
            : adapter.LocateAsync(what, ToLocate(care), wantsField, hint, ct)).ConfigureAwait(false);
        return located.GaveUp ? throw new ModelGaveUpException(located.Reason) : new Answer(located.Element, located.Reason, located.Compared);
    }

    private static LocateCare ToLocate(Care care) => care switch
    {
        Care.MustMatch => LocateCare.MustMatch,
        Care.MustBeGone => LocateCare.MustBeGone,
        _ => LocateCare.Act,
    };

    /// <summary>
    /// The only element the description names word for word, e.g. <c>Insert</c> or <c>the insert tab</c>. No model call. Null when none or more than one could be meant.
    /// Only among elements a model found on the picture: the system's own list can hold hidden and repeated names.
    /// </summary>
    /// <param name="usable">Whether the step could use the element, e.g. type into it.</param>
    public static UiElement? Named(IReadOnlyList<UiElement> elements, string description, Func<UiElement, bool> usable)
    {
        var seen = elements.Where(e => e.Id >= 1 && e.Source == ElementSource.Vision && !TextLines.Is(e) && usable(e)).ToList();
        var name = Article().Replace(description.Trim(), "").Trim();

        // "Insert" first: a button can be called "Next tab".
        var called = seen.Where(e => IsCalled(e, name)).ToList();
        if (called.Count == 0 && Kind().Match(name) is { Success: true } kind)
        {
            called = [.. seen.Where(e => IsCalled(e, name[..kind.Index]) && Kinds[kind.Groups[1].Value.ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal)].Contains(e.Role))];
        }

        return called.Count == 1 ? called[0] : null;

        static bool IsCalled(UiElement e, string name) => string.Equals(e.Name.Trim(), name.Trim().Trim('"'), StringComparison.OrdinalIgnoreCase);
    }

    // The tester's words for a kind of element, and the roles it can have.
    private static readonly Dictionary<string, string[]> Kinds = new(StringComparer.Ordinal)
    {
        ["button"] = ["Button", "SplitButton"],
        ["tab"] = ["TabItem"],
        ["tabitem"] = ["TabItem"],
        ["link"] = ["Hyperlink"],
        ["menu"] = ["MenuItem"],
        ["menuitem"] = ["MenuItem"],
        ["field"] = ["Edit", "ComboBox"],
        ["checkbox"] = ["CheckBox"],
    };

    [GeneratedRegex(@"\s+(button|tab|tab\s?item|link|menu|menu\s?item|field|check\s?box)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Kind();

    /// <summary>Whether the description means the whole window, e.g. <c>the page</c>. The model can't point at it: it has no number. Only a scroll uses it.</summary>
    public static bool MeansWindow(string description) => WholeWindow().IsMatch(description);

    [GeneratedRegex(@"^\s*(the\s+)?(whole\s+|main\s+|app\s+|browser\s+)?(window|page|web\s?page|screen)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WholeWindow();

    /// <summary>
    /// The element found in an earlier reading, in a new one: same role, name and locator (without its count, see <see cref="Locators"/>), the nearest to its old place. No model call.
    /// Null when it's gone.
    /// </summary>
    public static UiElement? Same(IReadOnlyList<UiElement> elements, UiElement found)
    {
        var exact = elements
            .Where(e => e.Id >= 1 && e.Role == found.Role && e.Name == found.Name && Locators.WithoutCount(e) == Locators.WithoutCount(found))
            .MinBy(e => DistanceSquared(e.Bounds, found.Bounds));
        if (exact is not null || found.Source != ElementSource.Vision || TextLines.Is(found) || found.Role == VisionRoles.ReadText)
        {
            return exact;
        }

        // The model names a detected box differently each time ("OK", "Ok button"), so the box is all that stays the same.
        return elements
            .Where(e => e.Id >= 1 && e.Source == ElementSource.Vision && !TextLines.Is(e) && e.Role != VisionRoles.ReadText)
            .Select(e => (Element: e, Iou: Overlap(e.Bounds, found.Bounds)))
            .Where(x => x.Iou >= 0.5)
            .OrderByDescending(x => x.Iou)
            .Select(x => x.Element)
            .FirstOrDefault();
    }

    /// <summary>
    /// <see cref="Same"/>, and also for a box the model drew on an earlier picture. A new reading doesn't have it: when the picture changed and
    /// the adapter read it anew, the model is asked again where <paramref name="what"/> is, so something that went away (a closed menu's item) isn't acted on
    /// at its old spot. Read with OCR, any changed pixel (a blinking cursor) makes a new reading; the very same picture keeps the boxes drawn on it,
    /// so <see cref="Same"/> finds them without a model call. Asked again, the model may name the box another way: see <see cref="SameThing"/>.
    /// Lines of text VERA read are not asked about again: gone from a reading, they are gone.
    /// </summary>
    /// <param name="screen">The new reading, which came from <paramref name="adapter"/>.</param>
    /// <param name="what">What the element was looked for as, e.g. the step's description.</param>
    /// <param name="hide">Takes the secrets out of the adapter's latest reading, as every reading is.</param>
    /// <param name="hint">What the model was told the first time, so it is told again; null says nothing.</param>
    /// <returns>The element, null when it's gone; and the reading to go on with: the adapter's latest, with <paramref name="screen"/>'s text, when the model was asked again.</returns>
    /// <exception cref="ModelGaveUpException">The model, asked again, said it can't tell.</exception>
    public static async Task<(UiElement? Element, ScreenState Screen)> FollowAsync(
        IAppAdapter adapter, ScreenState screen, UiElement found, string what, Care care, bool wantsField, Func<ScreenState, ScreenState> hide, CancellationToken ct,
        LocateHint? hint = null)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(found);
        ArgumentNullException.ThrowIfNull(hide);
        if (Same(screen.Elements, found) is { } same)
        {
            return (same, screen);
        }

        // Without a description the model would be asked for nothing: the box is gone.
        if (found.Source != ElementSource.Vision || found.Role == VisionRoles.ReadText || TextLines.Is(found) || string.IsNullOrWhiteSpace(what)
            || adapter is not ILocatingAdapter { CanLocate: true } locating)
        {
            return (null, screen);
        }

        var (element, _, _) = await LocateAsync(locating, what, care, wantsField, ct, hint).ConfigureAwait(false);
        if (locating.Latest is not { } latest)
        {
            return (null, screen);
        }

        var now = hide(latest) with { Texts = screen.Texts };
        return (element is null ? null : now.Elements.FirstOrDefault(e => e.Id == element.Id), now);
    }

    // Intersection over union of two boxes: 1 for the same box, 0 for boxes that don't touch.
    private static double Overlap(ScreenRect a, ScreenRect b)
    {
        long w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        long h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        if (w <= 0 || h <= 0)
        {
            return 0;
        }

        double inter = w * h;
        return inter / (((long)a.Width * a.Height) + ((long)b.Width * b.Height) - inter);
    }

    /// <summary>What the model would see in a reading, without the text inside fields: when it's the same, the model would answer the same.</summary>
    /// <remarks>
    /// For text VERA read, only its words without digits count: a clock or a percentage changes on every reading,
    /// and asking the model again for each would use up its quota. Text that appears or goes still counts.
    /// </remarks>
    public static string Seen(ScreenState screen) =>
        string.Join('\n', screen.Elements.Where(e => e.Id >= 1).Select(e => TextLines.Is(e)
            ? $"{e.Role}|{new string(e.Name.Where(c => !char.IsDigit(c)).ToArray())}"
            : $"{e.Role}|{e.Name}|{e.Bounds}|{e.IsEnabled}"));

    // Between the centres of two rectangles; long, so huge screens can't overflow.
    private static long DistanceSquared(ScreenRect a, ScreenRect b)
    {
        long dx = (a.X + (a.Width / 2)) - (b.X + (b.Width / 2));
        long dy = (a.Y + (a.Height / 2)) - (b.Y + (b.Height / 2));
        return (dx * dx) + (dy * dy);
    }

    // The description already starts with "the", "a" or "an", e.g. "the search button".
    [GeneratedRegex(@"^(the|a|an)\s", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Article();

    /// <summary>Whether two elements have the same name, apart from case and the spaces around it ("OK" and "Ok "): the model asked again may write it another way.</summary>
    public static bool SameName(UiElement a, UiElement b) =>
        string.Equals(a.Name.Trim(), b.Name.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether what the model found when asked again (<paramref name="again"/>) is what it found before (<paramref name="before"/>), so acting on it does what was approved:
    /// the same role and name (see <see cref="SameName"/>); or, for a box the model drew, anything on the same place, however the model names it this time
    /// ("Settings" button, "Gear icon" image). The same place: each box's centre is inside the other, so the click lands inside the box that was approved,
    /// and a smaller thing off its centre, or a neighbour, is not it.
    /// </summary>
    public static bool SameThing(UiElement before, UiElement again)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(again);
        return SameRoleAndName(before, again)
            || (before.Source == ElementSource.Vision && before.Role != VisionRoles.ReadText && !TextLines.Is(before) && SamePlace(before, again));
    }

    /// <summary>Whether two elements are on the same place, whatever they are called: each box's centre is inside the other, so a click on <paramref name="again"/> lands on <paramref name="before"/>.</summary>
    public static bool SamePlace(UiElement before, UiElement again)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(again);
        return Holds(again.Bounds, Centre(before.Bounds)) && ClickInside(before, again);

        // An element covers the half-open box [X, X + Width): the right and bottom edges are outside it.
        static (double X, double Y) Centre(ScreenRect r) => (r.X + (r.Width / 2.0), r.Y + (r.Height / 2.0));
        static bool Holds(ScreenRect r, (double X, double Y) p) => p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height;
    }

    /// <summary>Whether <see cref="SameThing"/> held by the place alone: the model, asked again, named or kinded the box another way.</summary>
    public static bool SameByPlaceOnly(UiElement before, UiElement again) =>
        !SameRoleAndName(before, again) && SameThing(before, again);

    /// <summary>Whether a click on <paramref name="target"/> (its box's middle, in whole pixels as the adapters click) lands inside the box of <paramref name="approved"/>.</summary>
    public static bool ClickInside(UiElement approved, UiElement target)
    {
        ArgumentNullException.ThrowIfNull(approved);
        ArgumentNullException.ThrowIfNull(target);
        int x = target.Bounds.X + (target.Bounds.Width / 2);
        int y = target.Bounds.Y + (target.Bounds.Height / 2);
        var r = approved.Bounds;
        return x >= r.X && x < r.X + r.Width && y >= r.Y && y < r.Y + r.Height;
    }

    private static bool SameRoleAndName(UiElement before, UiElement again) => again.Role == before.Role && SameName(again, before);

    /// <summary>
    /// Whether <paramref name="acted"/>, matched to <paramref name="approved"/> by place only (see <see cref="SameByPlaceOnly"/>), now has another name that is risky
    /// (<see cref="RiskRules.IsRisky"/>, which counts the never-do list too): the tester approved "Send", not "Delete account", so it isn't acted on.
    /// Another name that isn't risky ("Paper plane") is the same box in other words.
    /// </summary>
    public static bool RenamedToRisky(UiElement approved, UiElement acted, RiskRules rules)
    {
        ArgumentNullException.ThrowIfNull(approved);
        ArgumentNullException.ThrowIfNull(acted);
        ArgumentNullException.ThrowIfNull(rules);
        return !SameName(approved, acted) && rules.IsRisky(acted.Name);
    }

    /// <summary>Why VERA did nothing when <see cref="RenamedToRisky"/> holds, naming both, e.g. <c>button "Send" is now read as button "Delete account", so VERA did nothing.</c></summary>
    public static string Renamed(UiElement approved, UiElement acted) =>
        $"{Describe(approved)} is now read as {Describe(acted)}, so VERA did nothing.";

    /// <summary>
    /// What was acted on, in the tester's words: matched by place only, what was approved and how the model reads it now,
    /// e.g. <c>button "Send" (read again as image "Paper plane")</c>; else <paramref name="acted"/> as <see cref="Describe"/> says it.
    /// </summary>
    public static string DescribeActed(UiElement approved, UiElement acted) =>
        SameByPlaceOnly(approved, acted) ? $"{Describe(approved)} (read again as {Describe(acted)})" : Describe(acted);

    /// <summary>The element in a tester's words, e.g. <c>button "Search"</c> or <c>field "Email"</c>.</summary>
    /// <remarks>Steps recorded from pictures (#160) know only the text on a spot (no role) or near it.</remarks>
    public static string Describe(UiElement element)
    {
        var name = StepCommand.Quote(element.Name);
        var role = element.Role switch
        {
            "Edit" => "field",
            "Document" => "text area",
            "Hyperlink" => "link",
            "MenuItem" => "menu",
            "TabItem" => "tab",
            "ListItem" => "item",
            "ComboBox" => "combo",
            "RadioButton" => "radio",
            "SplitButton" => "button",
            VisionRoles.ReadText => "text",
            "IconNear" => "the icon near",
            "FieldNear" => "the field near",
            "TextUnder" => "the text area under",
            _ => element.Role.ToLowerInvariant(),
        };
        return role.Length == 0 ? name : $"{role} {name}";
    }
}

/// <summary>
/// The model gave up instead of answering, e.g. because the page never loaded, or answered with a spot instead of a numbered element.
/// A step it happens in is not done: Inconclusive, never Failed or Passed.
/// </summary>
internal sealed class ModelGaveUpException : Exception
{
    public ModelGaveUpException(string reason)
        : this($"The AI gave up: {reason}", "The AI gave up.")
    {
    }

    private ModelGaveUpException(string message, string withoutReason)
        : base(message) => WithoutReason = withoutReason;

    /// <summary>The message without the model's own words, which can repeat what it saw on the screen.</summary>
    public string WithoutReason { get; }

    public static ModelGaveUpException PointedAtSpot(string reason)
    {
        const string Spot = "The AI pointed at a spot, not at one of the numbered elements, so VERA can't tell which it is.";
        return new($"{Spot} {reason}".TrimEnd(), Spot);
    }
}
