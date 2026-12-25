using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vera.Application;

/// <summary>Something that has to be true for the test to pass.</summary>
/// <param name="Text">What has to be true, in plain words.</param>
/// <param name="Checks">The text of the steps that check it, as <see cref="StepCommand"/> writes them, so deleting another step doesn't mix them up.</param>
public sealed record PassCondition(string Text, IReadOnlyList<string> Checks);

/// <summary>Whether a condition of the test held.</summary>
public enum ConditionState
{
    Met,
    NotMet,

    /// <summary>No step checked it, or not every one of them finished.</summary>
    NotChecked,
}

/// <summary>
/// What the model understood from a task: the JSON between <c>&lt;task&gt;</c> and <c>&lt;/task&gt;</c> in its reply. A model wrote it, so it is read with care,
/// and one that can't be read is left out: the steps work without it.
/// </summary>
/// <param name="Goal">What the test is about.</param>
/// <param name="StartsFrom">How the app should be before the first step; null when not said.</param>
/// <param name="PassesWhen">What has to be true for the test to pass.</param>
/// <param name="Assumed">What the model decided on its own.</param>
/// <param name="Question">What the model asks before it can write steps; null when it asks nothing.</param>
public sealed partial record TaskSheet(string Goal, string? StartsFrom, IReadOnlyList<PassCondition> PassesWhen, IReadOnlyList<string> Assumed, string? Question = null)
{
    /// <summary>Added to the tester's words, so the reply starts with the sheet.</summary>
    internal const string Request = """
        First write what you understood, as JSON between <task> and </task>, then the short sentence, then the steps between <steps> and </steps>:
        <task>
        {"goal": "<what the test proves, one sentence>", "startsFrom": "<what must be open or true first, or null>", "site": "<the address of the site the test is about, like wikipedia.org, or null>", "passesWhen": [{"text": "<one thing that must be true at the end>", "checkedBy": [<numbers of the expect steps that check it, counting every step from 1>]}], "assumed": ["<something the tester didn't say and you decided>"], "way": "<which way through the app the steps go and why that one, one sentence>", "question": null}
        </task>
        <one short sentence>
        <steps>
        <one action per line, only in the forms you know: typing and then pressing enter are two lines>
        </steps>
        site is null for a desktop app, and never a page the task didn't tell you about; a well-known site the task only names, as in "on Wikipedia", may be given by its address.
        Before the first step, compare the window in <app> with where the test starts, for example the site it is about. If it isn't where the test starts, the first steps go there and the list ends with look again: in a web browser, type the site's address into the address bar and press enter. Never write a step for a page that isn't open yet.
        Write a question only when the answer would change what is tested, and then write no steps. Never write a password or another secret in it.
        """;

    // More than this is more than the tester reads. Only for what was assumed: a condition left out, that nothing checks, would let the test pass.
    private const int MaxAssumed = 10;
    private const int MaxLength = 200;

    /// <summary>The site the test is about, as <see cref="TestSite.Host"/>; null when it isn't about one.</summary>
    public string? Site { get; init; }

    /// <summary>Which way through the app the steps go, and why that one; null when the model didn't say.</summary>
    public string? Way { get; init; }

    /// <summary>Null when there is no sheet, or it can't be read.</summary>
    /// <param name="steps">The steps of the same reply: <c>checkedBy</c> counts them from 1.</param>
    /// <param name="whole">The steps are all the reply had, none left out, so a wrong number in <c>checkedBy</c> can be put right when there is only one check.</param>
    public static TaskSheet? Read(string reply, IReadOnlyList<StepCommand> steps, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(reply);
        ArgumentNullException.ThrowIfNull(steps);
        if (Sheets(reply, unfinished: false).Select(s => s.Json).FirstOrDefault() is not { } json)
        {
            return null;
        }

        // A value of the wrong type makes JsonElement throw InvalidOperationException, so does half an emoji written as \ud800.
        // Half an emoji in the reply itself is an ArgumentException.
        try
        {
            using var document = JsonDocument.Parse(StepProposal.WithoutFence(json));
            var root = document.RootElement;
            if (Text(Property(root, "goal")) is not { } goal)
            {
                return null;
            }

            var conditions = new List<PassCondition>();
            foreach (var entry in Items(root, "passesWhen"))
            {
                if (Text(Property(entry, "text")) is { } text)
                {
                    conditions.Add(new PassCondition(text, [.. ChecksOf(entry, steps)]));
                }
            }

            // Models count their steps wrong. One condition that a step is said to check, and one check: it can only be that one.
            if (whole && conditions is [{ Checks.Count: 0 } only] && steps.Where(StepProposal.IsCheck).ToList() is [var check] && NamesAStep(root))
            {
                conditions = [only with { Checks = [check.ToString()!] }];
            }

            return new TaskSheet(
                goal,
                Text(Property(root, "startsFrom")),
                [.. Joined(conditions)],
                [.. Items(root, "assumed").Select(a => Text(a)).OfType<string>().Take(MaxAssumed)],
                Text(Property(root, "question")))
            {
                // Anything but an address is no site, and the rest of the sheet still counts.
                Site = Property(root, "site") is { ValueKind: JsonValueKind.String } site ? TestSite.Read(site.GetString())?.Host : null,

                // Only told to the tester, so the rest counts without it too.
                Way = Property(root, "way") is { ValueKind: JsonValueKind.String } way ? Text(way) : null,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The conditions that no check step in these steps checks.</summary>
    public IReadOnlyList<string> Unchecked(IReadOnlyList<string> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return [.. PassesWhen.Where(c => !c.Checks.Any(steps.Contains)).Select(c => c.Text)];
    }

    /// <summary>Which conditions were met by these steps, all of the test's in the order they ran.</summary>
    /// <param name="steps">Each step's text and how it went; null when it wasn't reached. A check run twice counts both times.</param>
    public IReadOnlyList<(string Text, ConditionState State)> After(IEnumerable<(string Text, StepOutcome? Outcome)> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var ran = steps.ToList();
        return [.. PassesWhen.Select(c => (c.Text, State([.. ran.Where(s => c.Checks.Contains(s.Text)).Select(s => s.Outcome)])))];
    }

    // By the step's text, never its number, so a step the tester deleted or rewrote checks nothing.
    private static ConditionState State(IReadOnlyList<StepOutcome?> checks) =>
        checks.Contains(StepOutcome.CheckFailed) ? ConditionState.NotMet
        : checks.Count > 0 && checks.All(o => o == StepOutcome.Done) ? ConditionState.Met
        : ConditionState.NotChecked;

    /// <summary>
    /// Adds the checks and assumptions of a later part of the test. Conditions with the same text, apart from case, spaces and final punctuation, are joined
    /// and new ones are added; an assumption that is already there isn't repeated, and only as many are kept as in one sheet.
    /// The site and the way are the first ones that were named.
    /// </summary>
    public TaskSheet With(TaskSheet later)
    {
        ArgumentNullException.ThrowIfNull(later);
        return this with
        {
            PassesWhen = [.. Joined(PassesWhen.Concat(later.PassesWhen))],
            Assumed = [.. Assumed.Concat(later.Assumed).Distinct(StringComparer.OrdinalIgnoreCase).Take(MaxAssumed)],
            Site = Site ?? later.Site,
            Way = Way ?? later.Way,
        };
    }

    /// <summary>The sheet without a condition the tester doesn't need.</summary>
    /// <param name="condition">Its <see cref="PassCondition.Text"/>.</param>
    public TaskSheet Without(string condition) => this with { PassesWhen = [.. PassesWhen.Where(c => c.Text != condition)] };

    /// <summary>The sheet when the steps written with it don't run: nothing checks its conditions yet.</summary>
    public TaskSheet WithoutChecks() => this with { PassesWhen = [.. PassesWhen.Select(c => c with { Checks = [] })] };

    /// <summary>The reply without its task sheets; the reply itself when it has none.</summary>
    /// <param name="unfinished">Also without a sheet that doesn't end where it should, and everything after it: nobody knows where it stops.</param>
    internal static string Remove(string reply, bool unfinished)
    {
        var parts = new List<string>();
        var from = 0;
        foreach (var (index, length, _) in Sheets(reply, unfinished))
        {
            parts.Add(reply[from..index].Trim());
            from = index + length;
        }

        return from == 0 ? reply : string.Join('\n', parts.Append(reply[from..].Trim()).Where(p => p.Length > 0));
    }

    // Where the reply's sheets are, one without its tags too, and what is in them; null in one that doesn't end where it should.
    private static IEnumerable<(int Index, int Length, string? Json)> Sheets(string reply, bool unfinished)
    {
        var from = 0;
        if (UntaggedSheet.Find(reply, before: Blocks().Match(reply) is { Success: true } first ? first.Index : reply.Length) is { } untagged
            && (untagged.Json is not null || unfinished))
        {
            yield return untagged;
            from = untagged.Index + untagged.Length;
        }

        foreach (Match block in Blocks().Matches(reply, from))
        {
            if (block.Groups["json"] is { Success: true } json)
            {
                yield return (block.Index, block.Length, json.Value);
            }
            else if (unfinished && block.Groups["unfinished"].Success)
            {
                yield return (block.Index, block.Length, null);
            }
        }
    }

    // Every text the model wrote, masked before the sheet is kept. Checks stay: they are the steps' own texts, saved as they are, and After compares them.
    // This sheet itself when there was nothing to mask.
    internal TaskSheet Masked(Func<string, string> mask)
    {
        var masked = this with
        {
            Goal = mask(Goal),
            StartsFrom = StartsFrom is null ? null : mask(StartsFrom),
            PassesWhen = [.. PassesWhen.Select(c => c with { Text = mask(c.Text) })],
            Assumed = [.. Assumed.Select(mask)],
            Question = Question is null ? null : mask(Question),
            Site = Site is null ? null : mask(Site),
            Way = Way is null ? null : mask(Way),
        };
        return (masked.Goal, masked.StartsFrom, masked.Question, masked.Site, masked.Way) == (Goal, StartsFrom, Question, Site, Way)
            && masked.PassesWhen.SequenceEqual(PassesWhen) && masked.Assumed.SequenceEqual(Assumed) ? this : masked;
    }

    // For a reply that asks and writes steps anyway: the steps are used, and the tester reads what the model wasn't sure of.
    internal TaskSheet AssumingTheQuestion() =>
        Question is null ? this : this with { Assumed = [.. Assumed.Take(MaxAssumed - 1), $"Not sure: {Question}"], Question = null };

    private static IEnumerable<PassCondition> Joined(IEnumerable<PassCondition> conditions) => conditions
        .GroupBy(c => Key(c.Text), StringComparer.OrdinalIgnoreCase)
        .Select(same => new PassCondition(same.First().Text, [.. same.SelectMany(c => c.Checks).Distinct()]));

    // What makes two conditions the same one: a model writing it again may change the spaces and the final punctuation. Text that is nothing else stays as it is.
    private static string Key(string text)
    {
        var plain = Spaces().Replace(text, " ").Trim();
        return plain.TrimEnd('.', '!', '?', '…', ';', ' ') is { Length: > 0 } key ? key : plain;
    }

    // Only the numbers of expect steps count: a step that only does something checks nothing.
    private static IEnumerable<string> ChecksOf(JsonElement condition, IReadOnlyList<StepCommand> steps)
    {
        foreach (var item in Items(condition, "checkedBy"))
        {
            if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number) && number >= 1 && number <= steps.Count
                && StepProposal.IsCheck(steps[number - 1]))
            {
                yield return steps[number - 1].ToString()!;
            }
        }
    }

    // Whether a condition says that a step checks it. The number may be past the last step: models also count one too many.
    private static bool NamesAStep(JsonElement root) => Items(root, "passesWhen").SelectMany(c => Items(c, "checkedBy"))
        .Any(i => i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out var number) && number >= 1);

    // Null when the property is missing or null.
    private static JsonElement? Property(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;

    private static IEnumerable<JsonElement> Items(JsonElement from, string name) =>
        Property(from, name) is { } list ? list.EnumerateArray().Where(i => i.ValueKind != JsonValueKind.Null) : [];

    // Null when there is none or it is blank; text the tester couldn't check by reading it makes the whole sheet unreadable.
    private static string? Text(JsonElement? value)
    {
        if (value?.GetString()?.Trim() is not { Length: > 0 } text)
        {
            return null;
        }

        if (text.EnumerateRunes().Any(StepProposal.IsInvisible))
        {
            throw new JsonException("Invisible characters.");
        }

        // Not in the middle of a character that takes two.
        return text.Length <= MaxLength ? text : text[..(char.IsHighSurrogate(text[MaxLength - 1]) ? MaxLength - 1 : MaxLength)];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    // <task> starts a sheet only before {, [, " or a code fence: a sentence may mention the tag. Only {…} can be read, but none of them is shown.
    // A </task> inside a JSON text doesn't end the sheet.
    // A sheet never holds a line that starts the steps: then it wasn't closed where it should be.
    private const string Start = @"<task>(?=\s*(?:[{\[""]|```))";
    private const string Whole = Start + @"(?<json>(?>(?:""(?>(?:\\.|[^""\\\r\n])*)""|(?!</task>|^[ \t]*<steps>)[^""])*))</task>";

    // Read from left to right, each part whole, so a <task> in the steps is the steps' own text, and <steps> in a sheet the sheet's.
    // A code fence around a sheet belongs to it. An unfinished sheet takes the rest, which also keeps this quick on a long, odd reply.
    [GeneratedRegex(
        @"<steps>.*?(?:</steps>|\z)|^[ \t]*```(?>\w*\s*)" + Whole + @"\s*```|" + Whole + "|(?<unfinished>" + Start + ".*)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Blocks();
}
