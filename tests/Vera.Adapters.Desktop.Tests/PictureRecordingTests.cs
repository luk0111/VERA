using System.Threading.Channels;

namespace Vera.Adapters.Desktop.Tests;

/// <summary>The recorder's rules when the app is read as a picture (#160): typing comes from the keys, and a spot may have no text on it.</summary>
public sealed class PictureRecordingTests
{
    private const string HiddenKeys =
        "macOS hides what is typed into a password field, also Tab and Enter. Put your secret's name in that step and add the keys you pressed after it, or delete it if you typed nothing there.";

    private static readonly TypedInto Email = new("FieldNear", "Email", TypedAs.Visible);

    [Fact]
    public async Task Typing_after_a_click_on_an_empty_field_is_one_step()
    {
        var app = new FakePicture(Email) { [(10, 10)] = new("IconNear", "Email") };

        var actions = await RecordAsync(app, [.. Click(10, 10), .. Type("john"), Key("enter")]);

        actions.ShouldBe([new RecordedType("FieldNear", "Email", "john"), new RecordedPress("enter")]);
    }

    [Fact]
    public async Task A_click_without_text_is_written_when_the_tester_does_something_else()
    {
        var app = new FakePicture { [(10, 10)] = new("IconNear", "Search"), [(50, 10)] = new("", "Go") };

        var actions = await RecordAsync(app, [.. Click(10, 10), .. Click(50, 10)]);

        actions.ShouldBe([new RecordedClick("IconNear", "Search"), new RecordedClick("", "Go")]);
    }

    [Fact]
    public async Task A_click_without_text_is_written_at_the_end()
    {
        var app = new FakePicture { [(10, 10)] = new("IconNear", "Search") };

        (await RecordAsync(app, Click(10, 10))).ShouldBe([new RecordedClick("IconNear", "Search")]);
    }

    [Fact]
    public async Task A_click_without_text_is_written_before_a_click_outside_the_app()
    {
        // Typing after coming back to the app went somewhere else, so it must not swallow the icon's click.
        var app = new FakePicture(new TypedInto("FieldNear", "Notes", TypedAs.Visible)) { [(10, 10)] = new("IconNear", "Search") };

        var actions = await RecordAsync(app, [.. Click(10, 10), .. Click(900, 900), .. Type("cats")]);

        actions.ShouldBe([new RecordedClick("IconNear", "Search"), new RecordedType("FieldNear", "Notes", "cats")]);
    }

    [Fact]
    public async Task Typing_after_a_click_on_text_keeps_the_click()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "Search", TypedAs.Visible)) { [(10, 10)] = new("", "Search") };

        var actions = await RecordAsync(app, [.. Click(10, 10), .. Type("cats")]);

        actions.ShouldBe([new RecordedClick("", "Search"), new RecordedType("FieldNear", "Search", "cats")]);
    }

    [Fact]
    public async Task Typing_is_asked_about_with_the_spot_clicked_before_it()
    {
        var app = new FakePicture(Email, Email, Email) { [(10, 10)] = new("IconNear", "Email") };

        await RecordAsync(app, [.. Click(10, 10), .. Type("a"), Key("tab"), .. Type("b")]);

        // Tab moved on: where the second text went isn't known from the click.
        app.Asked.ShouldBe([(app[(10, 10)], "a"), (null, "b")]);
    }

    [Fact]
    public async Task Typing_starts_once_for_each_text()
    {
        var app = new FakePicture(Email, Email);

        await RecordAsync(app, [.. Type("john"), Key("tab"), .. Type("smith")]);

        app.Starts.ShouldBe(2);
    }

    [Fact]
    public async Task Backspace_takes_the_last_character_away()
    {
        var app = new FakePicture(Email);

        await RecordAsync(app, [.. Type("johm"), Key("backspace"), .. Type("n")]);

        app.Asked.ShouldBe([(null, "john")]);
    }

    [Fact]
    public async Task Hidden_text_becomes_a_secret_and_never_shows()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "Password", TypedAs.Hidden)) { [(10, 10)] = new("IconNear", "Password") };

        var actions = await RecordAsync(app, [.. Click(10, 10), .. Type("hunter2")]);

        actions.ShouldBe([
            new RecordedType("FieldNear", "Password", "{{secret:name}}"),
            new RecordedSkip("VERA couldn't see the text typed near \"Password\" on the screen, so it may be a password. Put your secret's name in that step, or the text if it isn't one."),
        ]);
        actions.ShouldAllBe(a => !a.ToString().Contains("hunter2"));
    }

    [Fact]
    public async Task Hidden_text_with_no_known_field_is_skipped()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "", TypedAs.Hidden));

        (await RecordAsync(app, Type("hunter2"))).ShouldBe([
            new RecordedSkip("Skipped typing VERA couldn't see on the screen: it may be a password. Add a step like: type \"{{secret:name}}\" into the password field."),
        ]);
    }

    [Fact]
    public async Task Keys_the_system_hides_become_a_secret_in_the_clicked_field()
    {
        // macOS gives no program the keys typed into a password field.
        var app = new FakePicture(Email, new TypedInto("FieldNear", "Password", TypedAs.Hidden)) { [(10, 10)] = new("IconNear", "Password") };

        var actions = await RecordAsync(app, [.. Type("john"), .. Click(10, 10), new HiddenKeysInput()]);

        actions.ShouldBe([
            new RecordedType("FieldNear", "Email", "john"),
            new RecordedType("FieldNear", "Password", "{{secret:name}}"),
            new RecordedSkip(HiddenKeys),
        ]);
        app.Asked.ShouldBe([(null, "john"), (app[(10, 10)], "")]);
    }

    [Fact]
    public async Task Keys_the_system_hides_in_an_unknown_field_are_told()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "", TypedAs.Hidden));

        (await RecordAsync(app, new HiddenKeysInput())).ShouldBe([
            new RecordedSkip("Skipped typing VERA couldn't see on the screen: it may be a password. Add a step like: type \"{{secret:name}}\" into the password field."),
        ]);
    }

    [Fact]
    public async Task The_picture_is_told_when_keys_were_hidden()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "Password", TypedAs.Hidden));

        await RecordAsync(app, new HiddenKeysInput(1200));

        app.Changes.ShouldBe([1200]);
    }

    [Fact]
    public async Task Typing_after_hidden_keys_is_a_new_text()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "Password", TypedAs.Hidden), Email) { [(10, 10)] = new("IconNear", "Password") };

        var actions = await RecordAsync(app, [.. Click(10, 10), new HiddenKeysInput(), .. Type("john")]);

        actions[^1].ShouldBe(new RecordedType("FieldNear", "Email", "john"));
        app.Starts.ShouldBe(2);
        app.Asked[^1].ShouldBe((null, "john"));
    }

    [Fact]
    public async Task A_click_VERA_cannot_see_in_the_app_is_told()
    {
        // The menu bar on a Mac belongs to the app, but isn't in its window.
        var app = new FakePicture { [(10, 10)] = new("", "Go") };
        app.Outside.Add((300, 5));

        (await RecordAsync(app, [.. Click(10, 10), .. Click(300, 5), new RightClickInput(300, 5), .. Click(900, 900)])).ShouldBe([
            new RecordedClick("", "Go"), new RecordedSkip("outside"), new RecordedSkip("outside")]);
    }

    [Theory]
    [InlineData("v", true)]
    [InlineData("x", true)]
    [InlineData("z", true)]
    [InlineData("y", true)]
    [InlineData("backspace", true)]
    [InlineData("left", false)]
    [InlineData("home", false)]
    [InlineData("delete", false)]
    public async Task Pasted_or_edited_text_is_skipped(string key, bool ctrl)
    {
        var app = new FakePicture(Email);

        var actions = await RecordAsync(app, [.. Type("john"), new KeyInput(key, ctrl, Shift: false, Alt: false), .. Type("x")]);

        actions.ShouldBe([
            new RecordedSkip("Skipped text that was pasted or edited near \"Email\". Add a step like: type \"your text\" into the field near \"Email\"."),
        ]);
    }

    [Fact]
    public async Task Pasting_into_a_clicked_field_is_told()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "", TypedAs.Hidden)) { [(10, 10)] = new("IconNear", "Email") };

        var actions = await RecordAsync(app, [.. Click(10, 10), new KeyInput("v", Ctrl: true, Shift: false, Alt: false)]);

        actions.ShouldBe([
            new RecordedClick("IconNear", "Email"),
            new RecordedSkip("Skipped text that was pasted or edited. Add a step like: type \"your text\" into the field."),
        ]);
    }

    [Fact]
    public async Task Arrows_after_a_click_on_an_icon_are_not_an_edited_text()
    {
        var app = new FakePicture { [(10, 10)] = new("IconNear", "Map") };

        (await RecordAsync(app, [.. Click(10, 10), Key("left"), Key("left")])).ShouldBe([new RecordedClick("IconNear", "Map")]);
    }

    [Fact]
    public async Task Copying_changes_nothing()
    {
        var app = new FakePicture(Email);

        var actions = await RecordAsync(app, [.. Type("john"), new KeyInput("c", Ctrl: true, Shift: false, Alt: false)]);

        actions.ShouldBe([new RecordedType("FieldNear", "Email", "john")]);
    }

    [Fact]
    public async Task A_next_line_of_text_is_skipped()
    {
        var app = new FakePicture(Email, new TypedInto("FieldNear", "Email", TypedAs.NextLine));

        var actions = await RecordAsync(app, [.. Type("a"), Key("enter"), .. Type("b")]);

        actions.ShouldBe([
            new RecordedType("FieldNear", "Email", "a"),
            new RecordedPress("enter"),
            new RecordedSkip("Skipped a line of text: VERA can't record text over several lines yet. Add it to the step before, with \\n between the lines."),
        ]);
    }

    [Fact]
    public async Task Text_right_under_the_last_one_is_another_field_unless_Enter_came_before_it()
    {
        // Fields of a small form are as close together as lines of text.
        var app = new FakePicture(Email, new TypedInto("FieldNear", "City", TypedAs.NextLine));

        var actions = await RecordAsync(app, [.. Type("a"), Key("tab"), .. Type("b")]);

        actions.ShouldBe([new RecordedType("FieldNear", "Email", "a"), new RecordedPress("tab"), new RecordedType("FieldNear", "City", "b")]);
    }

    [Fact]
    public async Task Text_with_nothing_near_it_is_skipped()
    {
        var app = new FakePicture(new TypedInto("FieldNear", "", TypedAs.Visible));

        (await RecordAsync(app, Type("john"))).ShouldBe([
            new RecordedSkip("Skipped typing with no text near it. Add a step like: type \"your text\" into the field."),
        ]);
    }

    [Fact]
    public async Task The_second_press_of_a_double_click_is_on_what_the_first_one_was()
    {
        // The app already changed under the pointer when the second press came.
        var app = new FakePicture { [(10, 10)] = new("", "report.txt") };
        var channel = Channel.CreateUnbounded<HookInput>();
        var now = Environment.TickCount64;
        channel.Writer.TryWrite(new ClickInput(10, 10, now));
        channel.Writer.TryWrite(new ReleaseInput(10, 10, now + 50));

        var actions = new List<RecordedAction>();
        var recording = Task.Run(
            async () =>
            {
                await foreach (var action in StepRecording.RecordAsync(channel.Reader, app, doubleClick: 60_000, TestContext.Current.CancellationToken))
                {
                    actions.Add(action);
                }
            },
            TestContext.Current.CancellationToken);
        await app.Idled.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        app[(10, 10)] = new("", "Loading");
        channel.Writer.TryWrite(new ClickInput(10, 10, now + 300));
        channel.Writer.TryWrite(new ReleaseInput(10, 10, now + 350));
        channel.Writer.Complete();
        await recording;

        actions.ShouldBe([new RecordedDoubleClick("", "report.txt")]);
    }

    [Fact]
    public async Task Letters_typed_with_AltGr_are_text()
    {
        var app = new FakePicture(Email);

        var actions = await RecordAsync(app, new KeyInput("a", Ctrl: true, Shift: false, Alt: true, Text: "ă"));

        actions.ShouldBe([new RecordedType("FieldNear", "Email", "ă")]);
    }

    [Fact]
    public async Task A_combo_is_still_a_step()
    {
        var app = new FakePicture(Email);

        var actions = await RecordAsync(app, [.. Type("john"), new KeyInput("s", Ctrl: true, Shift: false, Alt: false)]);

        actions.ShouldBe([new RecordedType("FieldNear", "Email", "john"), new RecordedPress("ctrl+s")]);
    }

    [Fact]
    public async Task Select_all_then_typing_writes_both()
    {
        var app = new FakePicture(Email) { [(10, 10)] = new("IconNear", "Email") };

        var actions = await RecordAsync(app, [.. Click(10, 10), new KeyInput("a", Ctrl: true, Shift: false, Alt: false), .. Type("new")]);

        actions.ShouldBe([new RecordedClick("IconNear", "Email"), new RecordedPress("ctrl+a"), new RecordedType("FieldNear", "Email", "new")]);
        app.Asked.ShouldBe([(app[(10, 10)], "new")]);
    }

    [Fact]
    public async Task Actions_with_nothing_near_are_skipped()
    {
        var app = new FakePicture { [(10, 10)] = new("IconNear", ""), [(90, 90)] = new("", "Folder") };

        (await RecordAsync(app, Click(10, 10))).ShouldBe([new RecordedSkip("Skipped a click with no text near it.")]);
        (await RecordAsync(app, new RightClickInput(10, 10))).ShouldBe([new RecordedSkip("Skipped a right click with no text near it.")]);
        (await RecordAsync(app, [new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1050), new ClickInput(10, 10, 1200), new ReleaseInput(10, 10, 1250)]))
            .ShouldBe([new RecordedSkip("Skipped a double click with no text near it.")]);
        (await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(90, 90))).ShouldBe([new RecordedSkip("Skipped a drag with no text near it.")]);
        (await RecordAsync(app, new ClickInput(90, 90), new ReleaseInput(10, 10))).ShouldBe([new RecordedSkip("Skipped a drag with no text near it.")]);
        (await RecordAsync(app, new ClickInput(90, 90), new ReleaseInput(900, 900))).ShouldBe([new RecordedSkip("Skipped a drag that didn't end in the app.")]);
    }

    [Fact]
    public async Task The_picture_is_told_about_moves_and_changes()
    {
        var app = new FakePicture(Email) { [(10, 10)] = new("", "Go") };

        await RecordAsync(app, new MoveInput(5, 5, 900), new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1050), new KeyInput("a", false, false, false, "a", 1100));

        app.Looks.ShouldBe(1);
        app.Changes.ShouldBe([1000, 1050, 1100]);
        app.Times.ShouldBe([1000]);
    }

    [Fact]
    public async Task A_name_of_one_letter_is_kept_with_a_warning()
    {
        // The maximize button's square is read as "o" (seen 2026-12-23), but "B" can really be a button.
        const string Warning = "VERA read only \"o\" there. If it's an icon, change that step to say what it is, e.g. click the maximize button.";
        var app = new FakePicture { [(10, 10)] = new("", "o") };

        (await RecordAsync(app, Click(10, 10))).ShouldBe([new RecordedClick("", "o"), new RecordedSkip(Warning)]);
        (await RecordAsync(app, new RightClickInput(10, 10))).ShouldBe([new RecordedRightClick("", "o"), new RecordedSkip(Warning)]);
    }

    [Fact]
    public async Task A_digit_is_a_name_without_a_warning()
    {
        // E.g. a calculator's buttons.
        var app = new FakePicture { [(10, 10)] = new("", "7") };

        (await RecordAsync(app, Click(10, 10))).ShouldBe([new RecordedClick("", "7")]);
    }

    private static HookInput[] Click(int x, int y) => [new ClickInput(x, y), new ReleaseInput(x, y)];

    private static HookInput[] Type(string text) =>
        [.. text.Select(c => new KeyInput(char.ToLowerInvariant(c).ToString(), Ctrl: false, char.IsUpper(c), Alt: false, c.ToString()))];

    private static KeyInput Key(string key) => new(key, Ctrl: false, Shift: false, Alt: false);

    private static async Task<List<RecordedAction>> RecordAsync(FakePicture app, params HookInput[] inputs)
    {
        var channel = Channel.CreateUnbounded<HookInput>();
        foreach (var input in inputs)
        {
            channel.Writer.TryWrite(input);
        }

        channel.Writer.Complete();
        var actions = new List<RecordedAction>();
        await foreach (var action in StepRecording.RecordAsync(channel.Reader, app, ct: TestContext.Current.CancellationToken))
        {
            actions.Add(action);
        }

        return actions;
    }

    private sealed record Spot(string Role, string Name);

    /// <summary>Spots by point, and the answers to give about typed text, in order.</summary>
    private sealed class FakePicture(params TypedInto[] answers) : Dictionary<(int X, int Y), Spot>, IRecordedElements<Spot>
    {
        private readonly Queue<TypedInto> _answers = new(answers);

        public List<(Spot? Clicked, string Text)> Asked { get; } = [];

        public List<long> Changes { get; } = [];

        public List<long> Times { get; } = [];

        /// <summary>Where the app is, but not in the picture.</summary>
        public HashSet<(int X, int Y)> Outside { get; } = [];

        public string? WhyUnseen(int x, int y) => Outside.Contains((x, y)) ? "outside" : null;

        public int Looks { get; private set; }

        public int Starts { get; private set; }

        public bool TypesFromKeys => true;

        /// <summary>Done when the recorder looked while the tester did nothing.</summary>
        public TaskCompletionSource Idled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Spot? At(int x, int y)
        {
            Idled.TrySetResult();
            return this.GetValueOrDefault((x, y));
        }

        public Spot? At(int x, int y, long time)
        {
            Times.Add(time);
            return this.GetValueOrDefault((x, y));
        }

        public void Look() => Looks++;

        public void Changed(long time) => Changes.Add(time);

        public bool NeedsNext(Spot element) => element.Role == "IconNear";

        public void TypingStarts() => Starts++;

        public TypedInto Typed(Spot? clicked, string text)
        {
            Asked.Add((clicked, text));
            return _answers.Dequeue();
        }

        public Spot? FocusedTextField() => null;

        public string Role(Spot element) => element.Role;

        public string Name(Spot element) => element.Name;

        public bool IsPassword(Spot element) => false;

        public bool IsTextArea(Spot element) => false;

        public string? Text(Spot element) => null;

        public bool HasSubmenu(Spot element) => false;
    }
}
