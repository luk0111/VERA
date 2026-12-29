using System.Threading.Channels;

using Vera.Core;

namespace Vera.Adapters.Desktop.Tests;

/// <summary>The recorder and the picture reader together, on one clock: a password must not get into a step or a message, whatever the page does.</summary>
public sealed class PicturePasswordTests
{
    private static readonly ScreenText User = Line("User", 20, 100);
    private static readonly ScreenText Password = Line("Password", 20, 140);
    private static readonly ScreenText Dots = Line("•••••••", 100, 140);
    private static readonly ScreenText Shown = Line("hunter2", 100, 140);

    [Fact]
    public async Task The_eye_icon_next_to_a_shown_password_is_not_named_by_it()
    {
        var actions = await RecordAsync(
            [(0, [User, Password]), (2100, [User, Password, Dots]), (4100, [User, Password, Shown]), (6100, [User, Password, Dots])],
            [.. Click(120, 146, 1000), .. Type("hunter2", 2000), .. Click(200, 146, 4000), Move(5000), .. Click(200, 146, 6000)]);

        actions.OfType<RecordedType>().ShouldBe([new RecordedType("FieldNear", "Password", "{{secret:name}}")]);
        actions.OfType<RecordedClick>().Select(c => c.Name).ShouldAllBe(n => n == "Password" || n == "•••••••");
        NoPassword(actions, "hunter2");
    }

    [Theory]
    [InlineData("hunter2")]
    [InlineData("hunterz")]
    [InlineData("hunter 2")]
    public async Task A_click_into_a_shown_password_is_named_by_its_label(string read)
    {
        var actions = await RecordAsync(
            [(0, [User, Password]), (2100, [User, Password, Dots]), (4100, [User, Password, Line(read, 100, 140)])],
            [.. Click(120, 146, 1000), .. Type("hunter2", 2000), .. Click(220, 146, 4000), Move(5000), .. Click(120, 146, 6000)]);

        actions.OfType<RecordedClick>().Last().ShouldBe(new RecordedClick("FieldNear", "Password"));
        actions[^1].ShouldBe(new RecordedSkip("VERA didn't use the text there as a name, because it may be a password. Check that step."));
        NoPassword(actions, read);
    }

    [Fact]
    public async Task A_shown_password_does_not_name_the_field_under_it()
    {
        ScreenText[] form = [Line("Password", 100, 100), Line("Confirm", 100, 150)];
        var actions = await RecordAsync(
            [(0, form), (4100, [Line("hunter2", 100, 100), form[1]]), (7100, [Line("hunter2", 100, 100), Line("•••••••", 100, 124)])],
            [.. Click(120, 106, 1000), .. Type("hunter2", 2000), .. Click(200, 106, 4000), Move(5000), .. Click(120, 130, 6000), .. Type("hunter2", 7000), Key("tab", 9000)]);

        NoPassword(actions, "hunter2");
    }

    [Fact]
    public async Task A_password_shown_as_the_button_goes_down_does_not_name_the_click()
    {
        // The name is read before the typing is found to be hidden.
        ScreenText[] form = [Line("Password", 20, 60)];
        var actions = await RecordAsync(
            [(0, form), (3000, [.. form, Line("hunter2", 100, 140)])],
            [.. Click(120, 146, 1000), .. Type("hunter2", 2000, every: 20), .. Click(200, 146, 3000)]);

        NoPassword(actions, "hunter2");
    }

    [Fact]
    public async Task A_pasted_or_filled_in_password_that_is_shown_is_not_a_name()
    {
        // VERA never saw the keys, so only the place tells.
        var actions = await RecordAsync(
            [(0, [User, Password, Dots]), (2100, [User, Password, Line("S3cret!", 100, 140)])],
            [Move(500), .. Click(200, 146, 2000), Move(3000), .. Click(200, 146, 4000), Move(5000), .. Click(120, 146, 6000)]);

        NoPassword(actions, "S3cret!");
        actions.OfType<RecordedClick>().Last().ShouldBe(new RecordedClick("FieldNear", "Password"));
    }

    [Fact]
    public async Task A_button_next_to_the_password_keeps_its_name()
    {
        var login = Line("Login", 200, 140);
        var actions = await RecordAsync(
            [(0, [User, Password, login]), (2100, [User, Password, Dots, login])],
            [Move(500), .. Click(120, 146, 1000), .. Type("hunter2", 2000), Move(3500), .. Click(210, 146, 4000)]);

        actions.OfType<RecordedClick>().Last().ShouldBe(new RecordedClick("", "Login"));
    }

    [Theory]
    [InlineData("Wrong user or password")]
    [InlineData("Hello admin")]
    [InlineData("admin")]
    public async Task A_password_like_the_user_name_stays_hidden_when_the_page_moves(string banner)
    {
        // Enter comes right after the last letter, and the page reacts before VERA has looked.
        ScreenText[] moved = [Line(banner, 20, 60), Line("User", 20, 124), Line("admin", 100, 124), Line("Password", 20, 164)];
        var actions = await RecordAsync(
            [(0, [User, Password]), (2100, [User, Line("admin", 100, 100), Password]), (4350, moved)],
            [.. Click(120, 106, 1000), .. Type("admin", 2000), Key("tab", 3000), .. Type("admin", 4000), Key("enter", 4360)]);

        actions.OfType<RecordedType>().Select(t => t.Text).ShouldBe(["admin", "{{secret:name}}"]);
    }

    [Theory]
    [InlineData("password", "Wrong password", 100, 100)]
    [InlineData("password", "Wrong password", 100, 60)]
    [InlineData("welcome", "Welcome", 100, 60)]
    public async Task A_password_that_is_a_word_of_the_page_after_it_stays_hidden(string password, string shown, int x, int y)
    {
        ScreenText[] form = [User, Line("Code", 20, 140)];
        ScreenText[] after = shown == "Welcome" ? [Line(shown, x, y)] : [.. form, Line(shown, x, y)];
        var actions = await RecordAsync(
            [(0, form), (2500, after)],
            [.. Click(120, 146, 1000), .. Type(password, 2000), Key("enter", 2510)]);

        actions.OfType<RecordedType>().Select(t => t.Text).ShouldAllBe(t => t == "{{secret:name}}");
    }

    [Fact]
    public async Task A_password_typed_over_its_placeholder_after_Tab_is_hidden_even_when_the_app_shows_it()
    {
        ScreenText[] form = [Line("tester", 100, 100), Line("Password", 100, 124)];
        var actions = await RecordAsync(
            [(0, form), (2100, [form[0], Line("hunter2", 100, 124)])],
            [Key("tab", 1000), .. Type("hunter2", 2000), Key("enter", 4000)]);

        NoPassword(actions, "hunter2");
    }

    [Fact]
    public async Task A_shown_password_with_an_icon_before_it_is_hidden()
    {
        // The lock icon is read as a letter, and is nearer than the label above.
        ScreenText[] form = [Line("Password", 80, 100), Line("a", 80, 124)];
        var actions = await RecordAsync(
            [(0, form), (2100, [.. form, Line("hunter2", 100, 124)])],
            [Key("tab", 1000), .. Type("hunter2", 2000), Key("enter", 4000)]);

        NoPassword(actions, "hunter2");
    }

    [Fact]
    public async Task A_menu_that_opens_a_moment_after_the_click_names_the_next_click()
    {
        var file = Line("File", 20, 20);
        var actions = await RecordAsync(
            [(0, [file, Line("Document", 20, 60)]), (1150, [file, Line("Open", 20, 60)])],
            [Move(500), .. Click(30, 26, 1000), new Pause(1080), .. Click(30, 66, 1620)]);

        actions.OfType<RecordedClick>().Select(c => c.Name).ShouldBe(["File", "Open"]);
    }

    [Fact]
    public async Task A_user_name_filled_in_by_a_dialog_that_opens_late_does_not_show_the_password()
    {
        var button = Line("Log on", 100, 60);
        ScreenText[] dialog = [button, User, Line("admin", 100, 100), Line("Code", 20, 140)];
        var actions = await RecordAsync(
            [(0, [button]), (1150, dialog)],
            [Move(500), .. Click(110, 66, 1000), new Pause(1080), .. Type("admin", 1500), Key("enter", 2500)]);

        actions.OfType<RecordedType>().ShouldAllBe(t => t.Text == "{{secret:name}}");
    }

    [Fact]
    public async Task Text_added_to_other_text_is_not_written_as_the_whole_text()
    {
        var note = Line("Note", 20, 100);
        var actions = await RecordAsync(
            [(0, [note, Line("hello", 100, 100)]), (2100, [note, Line("hello world", 100, 100)])],
            [Move(500), .. Click(135, 106, 1000), .. Type(" world", 2000), Key("tab", 4000)]);

        actions.OfType<RecordedType>().ShouldBeEmpty();
        actions.OfType<RecordedSkip>().ShouldContain(s => s.Reason.StartsWith("Skipped text that was pasted or edited"));
    }

    [Theory]
    [InlineData("hello world", "hello everyone")]
    [InlineData("hello world", "hello world")]
    public async Task Ordinary_text_typed_twice_is_written_both_times(string first, string second)
    {
        ScreenText[] form = [Line("Title", 20, 100), Line("Note", 20, 140)];
        var actions = await RecordAsync(
            [(0, form), (2500, [.. form, Line(first, 100, 100)]), (4500, [.. form, Line(first, 100, 100), Line(second, 100, 140)])],
            [Move(500), .. Click(120, 106, 1000), .. Type(first, 1500, every: 20), Key("tab", 3000), .. Type(second, 4000, every: 20), Key("tab", 5000)]);

        actions.OfType<RecordedType>().ShouldBe([new RecordedType("FieldNear", "Title", first), new RecordedType("FieldNear", "Note", second)]);
    }

    [Fact]
    public async Task The_same_text_typed_twice_is_written_next_to_a_password_field_too()
    {
        ScreenText[] form = [Line("City", 20, 100), Line("Ship to", 20, 120), Password];
        ScreenText[] first = [.. form, Line("London", 100, 100)];
        var actions = await RecordAsync(
            [(0, form), (2500, first), (4500, [.. first, Line("London", 100, 120)])],
            [Move(500), .. Click(120, 106, 1000), .. Type("London", 2000), Key("tab", 3000), .. Type("London", 4000), Key("tab", 5000)]);

        actions.OfType<RecordedType>().Select(t => t.Text).ShouldBe(["London", "London"]);
    }

    [Fact]
    public async Task The_same_text_typed_again_in_an_emptied_box_is_written_again()
    {
        var search = Line("Search:", 20, 100);
        var actions = await RecordAsync(
            [(0, [search]), (2500, [search, Line("cats", 100, 100)]), (3200, [search]), (4500, [search, Line("cats", 100, 100)])],
            [Move(500), .. Click(120, 106, 1000), .. Type("cats", 2000), Key("enter", 3000), Move(3500), .. Type("cats", 4000), Key("enter", 5000)]);

        actions.OfType<RecordedType>().Select(t => t.Text).ShouldBe(["cats", "cats"]);
    }

    [Fact]
    public async Task A_user_name_that_moves_up_does_not_show_the_same_password()
    {
        // A message above the form goes away on Enter; the title over it stays.
        var title = Line("Sign in", 100, 60);
        var actions = await RecordAsync(
            [(0, [title, User, Password]), (2100, [title, User, Line("admin", 100, 100), Password]), (4350, [title, Line("User", 20, 80), Line("admin", 100, 80), Line("Password", 20, 120)])],
            [Move(500), .. Click(120, 106, 1000), .. Type("admin", 2000), Key("tab", 3000), .. Type("admin", 4000), Key("enter", 4360)]);

        actions.OfType<RecordedType>().Select(t => t.Text).ShouldBe(["admin", "{{secret:name}}"]);
    }

    [Fact]
    public async Task A_password_whose_keys_the_system_hides_is_a_secret_and_never_a_name()
    {
        // As on a Mac: no keys from the password field, then the eye icon shows it.
        var tester = Line("tester", 100, 100);
        var actions = await RecordAsync(
            [(0, [User, Password]), (2050, [User, tester, Password]), (4600, [User, tester, Password, Dots]), (6100, [User, tester, Password, Shown])],
            [Move(500), .. Click(120, 106, 1000), .. Type("tester", 2000), Move(3500), .. Click(120, 146, 4000), new HiddenKeysInput(4200), Move(5500),
                .. Click(200, 146, 6000), Move(7000), .. Click(120, 146, 8000)]);

        actions.OfType<RecordedType>().ShouldBe([new RecordedType("FieldNear", "User", "tester"), new RecordedType("FieldNear", "Password", "{{secret:name}}")]);
        actions.OfType<RecordedClick>().Last().ShouldBe(new RecordedClick("FieldNear", "Password"));
        NoPassword(actions, "hunter2");
    }

    [Fact]
    public async Task A_second_password_field_is_a_secret_too_when_the_keys_stay_hidden()
    {
        var actions = await RecordSignUpAsync([.. Click(160, 186, 4000), new HiddenKeysInput(4600, Again: true)]);

        actions.OfType<RecordedType>().ShouldBe([
            new RecordedType("FieldNear", "Password", "{{secret:name}}"), new RecordedType("FieldNear", "Confirm password", "{{secret:name}}")]);
        actions.OfType<RecordedClick>().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(110, 266, "", "Sign up")]
    [InlineData(70, 346, "IconNear", "Remember me")]
    [InlineData(120, 106, "IconNear", "Password")]
    public async Task A_click_elsewhere_while_the_keys_stay_hidden_is_only_a_click(int x, int y, string role, string name)
    {
        // A button or a check box can leave the keyboard in the password field, and so can a click in the same field.
        var actions = await RecordSignUpAsync([.. Click(x, y, 4000), new HiddenKeysInput(4600, Again: true)]);

        actions.OfType<RecordedType>().ShouldBe([new RecordedType("FieldNear", "Password", "{{secret:name}}")]);
        actions[^1].ShouldBe(new RecordedClick(role, name));
    }

    // A form with two password fields: the first is typed into, then what comes next.
    private static Task<List<RecordedAction>> RecordSignUpAsync(HookInput[] next) => RecordAsync(
        [(0, [Line("Password", 20, 100), Line("Confirm password", 0, 180), Line("Sign up", 100, 260), Line("Remember me", 100, 340)])],
        [Move(500), .. Click(120, 106, 1000), new HiddenKeysInput(1200), Move(3000), .. next]);

    [Fact]
    public async Task An_ordinary_login_is_recorded()
    {
        ScreenText[] form = [User, Line("City", 20, 120), Password];
        var tester = Line("tester", 100, 100);
        var london = Line("London", 100, 120);
        var actions = await RecordAsync(
            [(0, form), (2050, [.. form, tester]), (4050, [.. form, tester, london]), (6050, [.. form, tester, london, Dots]), (8100, [Line("Welcome!", 200, 60)])],
            [Move(500), .. Click(120, 106, 1000), .. Type("tester", 2000), Key("tab", 3000), .. Type("London", 4000), Key("tab", 5000), .. Type("hunter2", 6000), Key("enter", 8000)]);

        actions.OfType<RecordedType>().ShouldBe([
            new RecordedType("FieldNear", "User", "tester"), new RecordedType("FieldNear", "City", "London"), new RecordedType("FieldNear", "Password", "{{secret:name}}")]);
    }

    private static void NoPassword(List<RecordedAction> actions, string password) =>
        actions.ShouldAllBe(a => !a.ToString()!.Contains(password, StringComparison.OrdinalIgnoreCase));

    private static HookInput[] Click(int x, int y, long time) => [new ClickInput(x, y, time), new ReleaseInput(x, y, time + 50)];

    private static HookInput[] Type(string text, long time, int every = 60) =>
        [.. text.Select((c, i) => new KeyInput(char.ToLowerInvariant(c).ToString(), Ctrl: false, char.IsUpper(c), Alt: false, c.ToString(), time + (i * every)))];

    private static KeyInput Key(string key, long time) => new(key, Ctrl: false, Shift: false, Alt: false, Time: time);

    // Far from everything, so VERA looks at the screen at that time.
    private static MoveInput Move(long time) => new(900, 900, time);

    private static ScreenText Line(string text, int x, int y) => new(text, new ScreenRect(x, y, text.Length * 6, 12), 1);

    /// <param name="screens">What the app shows, and from when.</param>
    private static async Task<List<RecordedAction>> RecordAsync((long From, ScreenText[] Lines)[] screens, HookInput[] inputs)
    {
        var app = new App(screens, inputs);
        var actions = new List<RecordedAction>();
        await foreach (var action in StepRecording.RecordAsync(app, new PictureElements(app, () => app.Now), ct: TestContext.Current.CancellationToken))
        {
            actions.Add(action);
        }

        return actions;
    }

    /// <summary>The tester does nothing, long enough for VERA to look.</summary>
    private sealed record Pause(long Time) : HookInput;

    /// <summary>The tester and the app: gives each input at its time, and shows what the app shows then. A reading takes 200 ms.</summary>
    private sealed class App((long From, ScreenText[] Lines)[] screens, HookInput[] inputs) : ChannelReader<HookInput>, IPictureWindow
    {
        private int _next;
        private TaskCompletionSource? _looked;

        public long Now { get; private set; }

        public bool IsAt(int x, int y) => true;

        public Task<IReadOnlyList<ScreenText>?> ReadAsync(Action taken)
        {
            var lines = screens.Last(s => s.From <= Now).Lines;
            taken();
            Now += 200;
            _looked?.TrySetResult();
            return Task.FromResult<IReadOnlyList<ScreenText>?>(lines);
        }

        public override bool TryRead(out HookInput item)
        {
            item = _next < inputs.Length ? inputs[_next] : null!;
            if (item is null)
            {
                return false;
            }

            _next++;
            if (item is Pause pause)
            {
                Now = Math.Max(Now, pause.Time);
                _looked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                return false;
            }

            Now = Math.Max(Now, item switch
            {
                ClickInput e => e.Time,
                ReleaseInput e => e.Time,
                MoveInput e => e.Time,
                KeyInput e => e.Time,
                HiddenKeysInput e => e.Time,
                _ => 0,
            });
            return true;
        }

        public override async ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken = default)
        {
            if (_looked is { } looked)
            {
                await looked.Task.WaitAsync(cancellationToken);
                _looked = null;
            }

            return _next < inputs.Length;
        }
    }
}
