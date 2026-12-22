using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Vera.Core;
using Vera.Knowledge;

namespace Vera.Application;

/// <summary>
/// The steps in a chat reply, between <c>&lt;steps&gt;</c> and <c>&lt;/steps&gt;</c>. A model wrote them, perhaps after reading text from the app, so they are only
/// a proposal: every line must be a step VERA knows (<see cref="StepParser"/>), and nothing runs until the tester has seen them and says so.
/// </summary>
/// <param name="Text">The reply without the steps, as the tester sees it.</param>
/// <param name="Steps">Empty when the reply proposes none, or when they can't be used.</param>
/// <param name="Problem">Why the proposed steps can't be used; null when they can, or when there are none.</param>
/// <param name="More">The list has <see cref="LookAgain"/>: the model needs to see the app again after these steps to write the next ones (#105). What the reply has after that line isn't in <paramref name="Steps"/>.</param>
public sealed partial record StepProposal(string Text, IReadOnlyList<StepCommand> Steps, string? Problem = null, bool More = false)
{
    /// <summary>More than this is a plan the tester can't check at a glance.</summary>
    public const int MaxSteps = 20;

    /// <summary>The line of a list after which the model needs to see the app again.</summary>
    public const string LookAgain = "look again";

    /// <summary>What the model understood from the task; null when the reply has no readable sheet. Without checks when its steps can't be used.</summary>
    public TaskSheet? Sheet { get; init; }

    /// <summary>Why VERA does something else first than the test says, in the tester's words; null when it doesn't.</summary>
    public string? Note { get; init; }

    private const string Open = "<steps>";
    private const string FindOpen = "<find>";

    /// <summary>Reads a finished reply. One bad line drops them all: a test with a step missing would check something else.</summary>
    /// <param name="apiKeyNames">Saved secrets that are VERA's own keys. A step that would type one into the app is refused.</param>
    /// <param name="rules">A click or drop on something in <see cref="RiskRules.NeverDo"/> is refused (#38); <see cref="RiskRules.Default"/> when null.</param>
    public static StepProposal Read(string reply, IReadOnlyCollection<string> apiKeyNames, RiskRules? rules = null)
    {
        ArgumentNullException.ThrowIfNull(reply);
        ArgumentNullException.ThrowIfNull(apiKeyNames);
        var proposal = ReadSteps(reply, apiKeyNames, rules ?? RiskRules.Default);

        // What the test is about is still true when its steps are wrong.
        return proposal.Problem is null ? proposal : proposal with { Sheet = TaskSheet.Read(reply, [])?.AssumingTheQuestion() };
    }

    private static StepProposal ReadSteps(string reply, IReadOnlyCollection<string> apiKeyNames, RiskRules rules)
    {
        if (IsActionJson(reply))
        {
            return new StepProposal("", [], "the reply was JSON, not a sentence and steps.");
        }

        // What the sheet says about steps is not a list of steps.
        var outside = TaskSheet.Remove(reply, unfinished: false);
        var blocks = Block().Matches(outside);
        var text = Visible(reply);
        if (blocks.Count == 0)
        {
            return outside.Contains(Open, StringComparison.OrdinalIgnoreCase)
                ? new StepProposal(text, [], "the list of steps was cut off.")
                : WithoutSteps(reply, text) is { Text: "", Sheet: null } && reply.Contains("<task>", StringComparison.OrdinalIgnoreCase)
                    ? new StepProposal("", [], "the reply was cut off.")
                    : WithoutSteps(reply, text);
        }

        if (blocks.Count > 1)
        {
            return new StepProposal(text, [], "there was more than one list of steps.");
        }

        var steps = new List<StepCommand>();

        // One for each line, as the model counted them in its sheet: a line can hold several.
        var numbered = new List<StepCommand>();
        var more = false;
        foreach (var raw in blocks[0].Groups["lines"].Value.Split('\n'))
        {
            var line = ListMark().Replace(raw.Trim(), "");
            if (line.Length == 0 || line.StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(line.TrimEnd('.'), LookAgain, StringComparison.OrdinalIgnoreCase))
            {
                // Models often write the whole test at once. What comes after was written without seeing the app: it is left out, and the model writes it
                // again once VERA has looked.
                more = true;
                break;
            }

            var before = steps.Count;
            foreach (var action in StepWording.Actions(line))
            {
                if (Add(StepWording.WithPlace(action, steps.LastOrDefault()), steps, apiKeyNames, rules) is { } problem)
                {
                    return new StepProposal(text, [], problem);
                }
            }

            // A comment is no step.
            if (steps.Count > before)
            {
                numbered.Add(steps[^1]);
            }
        }

        return steps.Count switch
        {
            0 when WithoutSteps(reply, text) is { Sheet.Question: not null } asking => asking,
            0 => new StepProposal(text, [], "the list of steps was empty."),
            > MaxSteps => new StepProposal(text, [], $"there were {steps.Count} steps, more than {MaxSteps}."),
            _ => new StepProposal(text, steps, More: more) { Sheet = TaskSheet.Read(reply, numbered, whole: !more)?.AssumingTheQuestion() },
        };
    }

    // Adds the step on the line; says why not when it can't be used.
    private static string? Add(string line, List<StepCommand> steps, IReadOnlyCollection<string> apiKeyNames, RiskRules rules)
    {
        if (HiddenValue().IsMatch(line))
        {
            return $"\"{line}\" uses a value that is hidden for privacy.";
        }

        if (line.EnumerateRunes().Any(IsInvisible))
        {
            return "a step had invisible characters in it.";
        }

        // Text in the app could talk the model into this; the tester would see only the secret's name.
        if (SecretPlaceholder.FindNames(line).Any(n => apiKeyNames.Any(k => SecretPlaceholder.SameSecret(k, n))))
        {
            return "a step would type VERA's own API key into the app.";
        }

        try
        {
            if (StepParser.Parse(line) is { } step)
            {
                // The model means a button; a tester's typo is only told when it runs.
                if (step is PressStep press && !StepParser.IsCombo(press.Keys) && !StepParser.IsKeyName(press.Keys))
                {
                    return $"\"{line}\" presses something that isn't a key. For a button or link write click, e.g. click {press.Keys}.";
                }

                if (step switch { ClickStep c => c.Target, DoubleClickStep c => c.Target, DragStep d => d.Destination, _ => null } is { } acted && rules.NeverDoIn(acted) is { } never)
                {
                    return $"\"{line}\" would {never}. VERA never does that in steps the AI proposes; write the step yourself if you mean it.";
                }

                if (ExpectGoneStep.Problem(step) is { } gone)
                {
                    return $"\"{line}\" can't be checked. {gone}";
                }

                steps.Add(step);
            }
        }
        catch (FormatException e)
        {
            return $"\"{line}\" isn't a step VERA knows. {e.Message}";
        }

        return null;
    }

    // A reply without steps may be a question. The tester has to see it, or they would answer something they never read.
    private static StepProposal WithoutSteps(string reply, string text)
    {
        var sheet = TaskSheet.Read(reply, []);
        if (sheet?.Question is { } question && !text.Contains(question, StringComparison.OrdinalIgnoreCase))
        {
            text = text.Length == 0 ? question : $"{text}\n{question}";
        }

        return new StepProposal(text, []) { Sheet = sheet };
    }

    /// <summary>The numbers, from 1, of the steps the tester should look at before they run (<see cref="DeservesALook"/>).</summary>
    /// <param name="rules">The words and keys that count; <see cref="RiskRules.Default"/> when null.</param>
    public IReadOnlyList<int> ToLookAt(RiskRules? rules = null) =>
        Steps.Select((step, i) => (step, number: i + 1)).Where(s => DeservesALook(s.step, rules)).Select(s => s.number).ToList();

    /// <summary>Whether a step checks anything. Without one, "passed" only means that VERA could do the steps.</summary>
    public bool ChecksSomething => Steps.Any(IsCheck);

    /// <summary>The reply lists what to do in words, which VERA can't run, instead of steps.</summary>
    public bool IsInWords => Problem is null && Steps.Count == 0 && Sheet?.Question is null && Text.Split('\n').Count(l => ListMark().IsMatch(l.Trim())) > 1;

    /// <summary>
    /// What of a reply to show, also while it is still arriving: without the task sheet, the steps and what to find, and without a tag that has only
    /// partly arrived.
    /// </summary>
    public static string Visible(string reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        return HideTag(HideTag(HideArriving(TaskSheet.Remove(reply, unfinished: true)), Open, Block()), FindOpen, ChatFind.Block());
    }

    internal static bool IsCheck(StepCommand step) => step is ExpectShownStep or ExpectGoneStep or ExpectContainsStep or ExpectTitleStep;

    // Hides a whole block or an unfinished one.
    private static string HideTag(string reply, string open, Regex pattern)
    {
        var start = reply.IndexOf(open, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return reply;
        }

        var after = pattern.Match(reply) is { Success: true } found ? reply[(found.Index + found.Length)..] : "";
        return (reply[..start].TrimEnd() + (string.IsNullOrWhiteSpace(after) || after.Contains(open, StringComparison.OrdinalIgnoreCase) ? "" : "\n" + after.Trim())).Trim();
    }

    // Hides what may still become a block at the end of a reply: the start of an opening tag, and a code fence with nothing in it yet.
    private static string HideArriving(string reply)
    {
        if (ArrivingTag().Match(reply) is { Success: true } tag)
        {
            reply = reply[..tag.Index].TrimEnd();
        }

        // After an odd number of fences the last one ends a code block.
        return ArrivingFence().Match(reply) is { Success: true } fence && FenceLine().Count(reply[..fence.Index]) % 2 == 0
            ? reply[..fence.Index].TrimEnd()
            : reply;
    }

    /// <summary>
    /// Whether the whole reply is an action written as JSON, e.g. an action "key_combination" with its keys (#78). Models used to driving a computer
    /// sometimes answer a message like <c>type "cats" into the search field</c> that way. VERA can't run it and the tester has no use for it.
    /// </summary>
    public static bool IsActionJson(string reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var text = WithoutFence(reply);
        if (!StartsLikeJson(text))
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(text);
            var first = json.RootElement.ValueKind == JsonValueKind.Array && json.RootElement.GetArrayLength() > 0 ? json.RootElement[0] : json.RootElement;
            return first.ValueKind == JsonValueKind.Object
                && first.EnumerateObject().Any(p => ActionNames.Contains(p.Name, StringComparer.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>What is inside a code fence around the whole text; the text itself when there is none.</summary>
    internal static string WithoutFence(string text) => Fence().Match(text) is { Success: true } fence ? fence.Groups["inside"].Value.Trim() : text;

    /// <summary>Whether a reply that is still arriving may turn out to be <see cref="IsActionJson"/>, so it isn't shown yet.</summary>
    public static bool StartsLikeJson(string replySoFar)
    {
        ArgumentNullException.ThrowIfNull(replySoFar);
        var start = replySoFar.TrimStart();
        return start.StartsWith('{') || start.StartsWith("[{", StringComparison.Ordinal) || start.StartsWith("```json", StringComparison.OrdinalIgnoreCase)
            || (start.Length > 0 && "```json".StartsWith(start, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] ActionNames = ["action", "actions", "steps", "tool", "tool_name", "function", "command", "keys"];

    /// <summary>
    /// Whether a step may change or send something, so the tester looks at it before running. Wider than what a run asks about:
    /// a run asks only before clicks and drops on risky names, and nothing at all before keys.
    /// </summary>
    /// <param name="rules">The words and keys that count; <see cref="RiskRules.Default"/> when null.</param>
    public static bool DeservesALook(StepCommand step, RiskRules? rules = null) => step switch
    {
        PressStep p => RiskyKeys().IsMatch(p.Keys) || (rules ?? RiskRules.Default).IsRiskyKey(p.Keys),
        ClickStep c => (rules ?? RiskRules.Default).IsRisky(c.Target),
        DoubleClickStep c => (rules ?? RiskRules.Default).IsRisky(c.Target),
        DragStep => true,
        TypeStep t => SecretPlaceholder.FindNames(t.Text).Count > 0,
        _ => false,
    };

    /// <summary>Whether a step only opens a site and sends nothing: enter, right after a browser's address bar got the site's address.</summary>
    /// <param name="before">The step before it; null when there is none.</param>
    /// <param name="app">The program the steps are for.</param>
    public static bool OnlyOpensASite(StepCommand step, StepCommand? before, string app) =>
        UiKnowledge.Default.IsBrowser(app) && TestSite.OpenedBy(before, step) is not null;

    // Characters the tester can't see, or that hide or reorder text (zero width, right to left, tags): they couldn't check such a step by reading it.
    // Whole characters, not halves: some are two chars long.
    internal static bool IsInvisible(Rune c) => c.Value != '\t' && Rune.GetUnicodeCategory(c) is
        UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
        or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate
        || c.Value is 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800;

    [GeneratedRegex(@"<steps>(?<lines>.*?)</steps>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Block();

    [GeneratedRegex(@"^\s*```(json)?(?<inside>.*)```\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    // After a whole <task> it takes {, [, " or a code fence to know that it starts a sheet.
    [GeneratedRegex(@"(?:<|<s|<st|<ste|<step|<steps|<f|<fi|<fin|<find|<t|<ta|<tas|<task|<task>\s*`{0,2})\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArrivingTag();

    // Also when only the start of its closing fence is there: the sheet that was in it is already hidden.
    [GeneratedRegex(@"^[ \t]*(?:`{1,2}|```(?>\w*\s*)`{0,2})\z", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ArrivingFence();

    [GeneratedRegex(@"^[ \t]*```", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex FenceLine();

    // "1. ", "2) ", "- " in front of a step.
    [GeneratedRegex(@"^(\d+[.)]|[-*•])\s+")]
    private static partial Regex ListMark();

    [GeneratedRegex(@"\[(email|phone|card number|code|hidden)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HiddenValue();

    // Enter sends, Delete removes, and a combo can do anything (ctrl+s, alt+f4).
    [GeneratedRegex(@"\+|\b(enter|return|delete|del|backspace)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RiskyKeys();
}
