using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Vera.Adapters.Desktop.Tests;

public sealed class StepRecorderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0x0Du, "enter")]
    [InlineData(0x1Bu, "esc")]
    [InlineData(0x74u, "f5")]
    [InlineData(0x53u, "s")]
    [InlineData(0x37u, "7")]
    [InlineData(0x25u, "left")]
    public void Windows_keys_get_veras_names(uint vk, string name) => StepRecorder.KeyName(vk).ShouldBe(name);

    [Theory]
    [InlineData(0x11u)]
    [InlineData(0xA0u)]
    [InlineData(0x5Bu)]
    public void Modifiers_and_unknown_windows_keys_have_no_name(uint vk) => StepRecorder.KeyName(vk).ShouldBeNull();

    [Theory]
    [InlineData("a", false, false, "a")]
    [InlineData(" ", false, false, " ")]
    [InlineData("ă", true, true, "ă")]
    [InlineData("s", true, false, null)]
    [InlineData("f", false, true, null)]
    [InlineData("\r", false, false, null)]
    [InlineData("", false, false, null)]
    [InlineData(null, false, false, null)]
    public void Only_typing_gives_text(string? character, bool ctrl, bool alt, string? expected) =>
        StepRecorder.Typed(character, ctrl, alt).ShouldBe(expected);

    [Theory]
    [InlineData("enter")]
    [InlineData("tab")]
    [InlineData("esc")]
    [InlineData("f5")]
    [InlineData("f12")]
    public void Action_keys_are_steps(string key) => StepRecording.KeyName(key, ctrl: false, shift: false, alt: false, Focus.Other).ShouldBe(key);

    [Fact]
    public void Combos_are_written_ctrl_shift_alt_then_the_key()
    {
        StepRecording.KeyName("s", ctrl: true, shift: false, alt: false, Focus.Other).ShouldBe("ctrl+s");
        StepRecording.KeyName("s", ctrl: true, shift: true, alt: false, Focus.Field).ShouldBe("ctrl+shift+s");
        StepRecording.KeyName("tab", ctrl: false, shift: true, alt: false, Focus.Field).ShouldBe("shift+tab");
        StepRecording.KeyName("f", ctrl: false, shift: false, alt: true, Focus.Other).ShouldBe("alt+f");
    }

    [Theory]
    [InlineData("a", false)]
    [InlineData("a", true)]
    [InlineData("space", false)]
    [InlineData("left", false)]
    [InlineData("f", false)]
    public void Plain_typing_is_left_to_the_fields_text(string key, bool shift)
    {
        StepRecording.KeyName(key, ctrl: false, shift, alt: false, Focus.Field).ShouldBeNull();
        StepRecording.KeyName(key, ctrl: false, shift, alt: false, Focus.Other).ShouldBeNull();
    }

    [Theory]
    [InlineData("c")]
    [InlineData("x")]
    [InlineData("v")]
    [InlineData("left")]
    public void Editing_combos_in_a_field_are_not_steps(string key)
    {
        StepRecording.KeyName(key, ctrl: true, shift: false, alt: false, Focus.Field).ShouldBeNull();
        StepRecording.KeyName(key, ctrl: true, shift: false, alt: false, Focus.TextArea).ShouldBeNull();
    }

    [Fact]
    public void Select_all_in_a_field_is_a_step()
    {
        StepRecording.KeyName("a", ctrl: true, shift: false, alt: false, Focus.Field).ShouldBe("ctrl+a");
        StepRecording.KeyName("a", ctrl: true, shift: false, alt: false, Focus.TextArea).ShouldBe("ctrl+a");
    }

    [Fact]
    public async Task Typing_over_a_select_all_is_still_written_for_the_same_field()
    {
        var page = new FakeElement("Document", "Text editor", "old", "old", "new") { IsTextArea = true };
        var app = new FakeApp { [(10, 10)] = page };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new KeyInput("a", Ctrl: true, Shift: false, Alt: false), Key("f5"));

        actions.ShouldBe([
            new RecordedClick("Document", "Text editor"),
            new RecordedPress("ctrl+a"),
            new RecordedType("Document", "Text editor", "new"),
            new RecordedPress("f5"),
        ]);
    }

    [Fact]
    public void Editing_combos_outside_a_field_are_steps() =>
        StepRecording.KeyName("v", ctrl: true, shift: false, alt: false, Focus.Other).ShouldBe("ctrl+v");

    [Fact]
    public void Enter_and_tab_in_a_text_area_are_part_of_the_text()
    {
        StepRecording.KeyName("enter", ctrl: false, shift: false, alt: false, Focus.TextArea).ShouldBeNull();
        StepRecording.KeyName("tab", ctrl: false, shift: false, alt: false, Focus.TextArea).ShouldBeNull();
        StepRecording.KeyName("enter", ctrl: false, shift: false, alt: false, Focus.Field).ShouldBe("enter");
    }

    [Fact]
    public async Task Typing_in_a_clicked_field_is_written_when_the_tester_moves_on()
    {
        var search = new FakeElement("Edit", "Search", "", "cats");
        var go = new FakeElement("Button", "Go");
        var app = new FakeApp { [(10, 10)] = search, [(50, 10)] = go };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ClickInput(50, 10));

        actions.ShouldBe([
            new RecordedClick("Edit", "Search"),
            new RecordedType("Edit", "Search", "cats"),
            new RecordedClick("Button", "Go"),
        ]);
    }

    [Fact]
    public async Task An_action_key_writes_the_typing_first_then_the_key()
    {
        var search = new FakeElement("Edit", "Search", "", "cats");
        var app = new FakeApp { [(10, 10)] = search };

        var actions = await RecordAsync(app, new ClickInput(10, 10), Key("enter"));

        actions.ShouldBe([new RecordedClick("Edit", "Search"), new RecordedType("Edit", "Search", "cats"), new RecordedPress("enter")]);
    }

    [Fact]
    public async Task Typing_without_a_click_uses_the_focused_field_and_is_written_at_the_end()
    {
        var app = new FakeApp { Focused = new FakeElement("Edit", "Search", "cats") };

        var actions = await RecordAsync(app, Key("c"));

        actions.ShouldBe([new RecordedType("Edit", "Search", "cats")]);
    }

    [Fact]
    public async Task A_field_left_unchanged_writes_no_typing()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Edit", "Search", "old") };

        var actions = await RecordAsync(app, new ClickInput(10, 10));

        actions.ShouldBe([new RecordedClick("Edit", "Search")]);
    }

    [Fact]
    public async Task Password_fields_are_never_read()
    {
        var password = new FakeElement("Edit", "Password", "secret") { IsPassword = true };
        var app = new FakeApp { [(10, 10)] = password };

        var actions = await RecordAsync(app, new ClickInput(10, 10), Key("p"));

        actions.Count.ShouldBe(2);
        actions[0].ShouldBe(new RecordedClick("Edit", "Password"));
        actions[1].ShouldBeOfType<RecordedSkip>().Reason.ShouldContain("{{secret:name}}");
        password.TextReads.ShouldBe(0);
    }

    [Fact]
    public async Task Nameless_elements_and_clicks_outside_the_app_are_not_steps()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Button", " ") };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ClickInput(99, 99));

        actions.ShouldHaveSingleItem().ShouldBeOfType<RecordedSkip>().Reason.ShouldContain("no name");
    }

    [Theory]
    [InlineData("a\rb\rc")] // Windows' rich text areas, such as Notepad's page
    [InlineData("a\r\nb\nc")]
    public async Task Text_with_several_lines_is_written_with_n_line_breaks(string typed)
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Document", "Text editor", "", typed) { IsTextArea = true } };

        var actions = await RecordAsync(app, new ClickInput(10, 10), Key("esc"));

        actions.ShouldBe([new RecordedClick("Document", "Text editor"), new RecordedType("Document", "Text editor", "a\nb\nc"), new RecordedPress("esc")]);
    }

    [Fact]
    public async Task A_name_on_several_lines_is_written_on_one()
    {
        var app = new FakeApp
        {
            [(10, 10)] = new FakeElement("Button", "Save\r\n  file"),
            [(20, 20)] = new FakeElement("Edit", "Notes\nfor today", "", "cats"),
        };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ClickInput(20, 20), Key("esc"));

        actions.ShouldBe([
            new RecordedClick("Button", "Save file"),
            new RecordedClick("Edit", "Notes for today"),
            new RecordedType("Edit", "Notes for today", "cats"),
            new RecordedPress("esc"),
        ]);
    }

    [Fact]
    public async Task Dragging_one_element_onto_another_is_a_drag()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("TabItem", "Cats"), [(80, 10)] = new FakeElement("TabItem", "Dogs") };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(80, 10));

        actions.ShouldBe([new RecordedDrag("TabItem", "Cats", "TabItem", "Dogs")]);
    }

    [Fact]
    public async Task A_small_slip_while_clicking_is_still_a_click()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Button", "Go") };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(13, 12));

        actions.ShouldBe([new RecordedClick("Button", "Go")]);
    }

    [Fact]
    public async Task Dragging_within_the_same_element_is_a_click()
    {
        var list = new FakeElement("ListItem", "Cats");
        var app = new FakeApp { [(10, 10)] = list, [(40, 10)] = list };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(40, 10));

        actions.ShouldBe([new RecordedClick("ListItem", "Cats")]);
    }

    [Fact]
    public async Task Selecting_text_in_a_field_with_the_mouse_is_a_click_on_the_field()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Edit", "Search", "cats"), [(80, 10)] = new FakeElement("Button", "Go") };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(80, 10));

        actions.ShouldBe([new RecordedClick("Edit", "Search")]);
    }

    [Fact]
    public async Task A_drag_that_ends_on_nothing_is_skipped()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("ListItem", "Cats") };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(80, 80));

        actions.ShouldHaveSingleItem().ShouldBeOfType<RecordedSkip>().Reason.ShouldContain("drag");
    }

    [Fact]
    public async Task Wheel_turns_in_one_place_are_one_scroll()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("ListItem", "Cats") };

        var actions = await RecordAsync(app, Wheel(10, 10, 1), Wheel(11, 10, 1), Wheel(10, 12, 1), Key("esc"));

        actions.ShouldBe([new RecordedScroll("ListItem", "Cats", "down", 3), new RecordedPress("esc")]);
    }

    [Fact]
    public async Task A_new_direction_or_place_starts_a_new_scroll()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("ListItem", "Cats"), [(60, 60)] = new FakeElement("Document", "Page") };

        var actions = await RecordAsync(app, Wheel(10, 10, 1), Wheel(10, 10, 1), Wheel(10, 10, -1), Wheel(60, 60, 0, right: 1));

        actions.ShouldBe([
            new RecordedScroll("ListItem", "Cats", "down", 2),
            new RecordedScroll("ListItem", "Cats", "up", 1),
            new RecordedScroll("Document", "Page", "right", 1),
        ]);
    }

    [Fact]
    public async Task Scrolling_over_nothing_nameable_scrolls_the_window()
    {
        var actions = await RecordAsync(new FakeApp(), Wheel(10, 10, -1));

        actions.ShouldBe([new RecordedScroll("", "", "up", 1)]);
    }

    [Fact]
    public async Task Scrolling_in_another_app_is_not_a_step()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("ListItem", "Cats") };
        app.Outside.Add((900, 10));

        var actions = await RecordAsync(app, Wheel(900, 10, 5), Wheel(10, 10, 1), Wheel(900, 10, -3), Key("esc"));

        actions.ShouldBe([new RecordedScroll("ListItem", "Cats", "down", 1), new RecordedPress("esc")]);
    }

    [Fact]
    public async Task Touchpad_parts_of_a_notch_add_up_and_count_at_least_one()
    {
        var parts = Enumerable.Repeat<HookInput>(Wheel(10, 10, 0.25), 8).ToArray();

        (await RecordAsync(new FakeApp(), parts)).ShouldBe([new RecordedScroll("", "", "down", 2)]);
        (await RecordAsync(new FakeApp(), Wheel(10, 10, 0.1))).ShouldBe([new RecordedScroll("", "", "down", 1)]);
    }

    [Fact]
    public async Task A_long_scroll_is_split_at_fifty_notches()
    {
        var turns = Enumerable.Repeat<HookInput>(Wheel(10, 10, 1), 60).ToArray();

        var actions = await RecordAsync(new FakeApp(), turns);

        actions.ShouldBe([new RecordedScroll("", "", "down", 50), new RecordedScroll("", "", "down", 10)]);
    }

    [Fact]
    public async Task Typing_is_written_before_a_scroll_and_the_field_keeps_going()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Edit", "Search", "", "cats", "cats and dogs") };

        var actions = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(10, 10), Wheel(90, 90, 1), Key("enter"));

        actions.ShouldBe([
            new RecordedClick("Edit", "Search"),
            new RecordedType("Edit", "Search", "cats"),
            new RecordedScroll("", "", "down", 1),
            new RecordedType("Edit", "Search", "cats and dogs"),
            new RecordedPress("enter"),
        ]);
    }

    [Fact]
    public async Task Resting_on_a_submenu_item_is_a_hover()
    {
        var app = new FakeApp
        {
            [(10, 10)] = new FakeElement("MenuItem", "Recent") { HasSubmenu = true },
            [(90, 10)] = new FakeElement("MenuItem", "notes.txt"),
        };

        var actions = await RecordAsync(app, new MoveInput(10, 10, 0), new MoveInput(50, 10, 600), new ClickInput(90, 10), new ReleaseInput(90, 10));

        actions.ShouldBe([new RecordedHover("MenuItem", "Recent"), new RecordedClick("MenuItem", "notes.txt")]);
    }

    [Fact]
    public async Task Passing_over_a_submenu_item_or_resting_on_a_plain_one_is_no_hover()
    {
        var app = new FakeApp
        {
            [(10, 10)] = new FakeElement("MenuItem", "Recent") { HasSubmenu = true },
            [(50, 10)] = new FakeElement("MenuItem", "Save"),
        };

        var actions = await RecordAsync(app, new MoveInput(10, 10, 0), new MoveInput(50, 10, 100), new MoveInput(60, 10, 900), Key("esc"));

        actions.ShouldBe([new RecordedPress("esc")]);
    }

    [Fact]
    public async Task Resting_then_clicking_the_same_item_is_only_the_click()
    {
        var recent = new FakeElement("MenuItem", "Recent") { HasSubmenu = true };
        var app = new FakeApp { [(10, 10)] = recent, [(11, 10)] = recent };

        var actions = await RecordAsync(app, new MoveInput(10, 10, 0), new MoveInput(11, 10, 700), new ClickInput(11, 10), new ReleaseInput(11, 10));

        actions.ShouldBe([new RecordedClick("MenuItem", "Recent")]);
    }

    [Fact]
    public async Task Resting_on_the_same_item_again_is_written_once_and_a_hover_with_nothing_after_is_dropped()
    {
        var recent = new FakeElement("MenuItem", "Recent") { HasSubmenu = true };
        var app = new FakeApp { [(10, 10)] = recent, [(12, 10)] = recent, [(90, 10)] = new FakeElement("Button", "Go") };

        var once = await RecordAsync(app, new MoveInput(10, 10, 0), new MoveInput(12, 10, 600), new MoveInput(13, 10, 1300), new ClickInput(90, 10));
        var none = await RecordAsync(app, new MoveInput(10, 10, 0), new MoveInput(12, 10, 600));

        once.ShouldBe([new RecordedHover("MenuItem", "Recent"), new RecordedClick("Button", "Go")]);
        none.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_click_clears_the_rest_so_no_hover_follows_it()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("MenuItem", "Recent") { HasSubmenu = true } };

        var actions = await RecordAsync(app, new MoveInput(10, 10, 0), new ClickInput(10, 10), new ReleaseInput(10, 10), new MoveInput(30, 10, 900), Key("esc"));

        actions.ShouldBe([new RecordedClick("MenuItem", "Recent"), new RecordedPress("esc")]);
    }

    [Theory]
    [InlineData(false, "File")]
    [InlineData(true, "Close")]
    public async Task A_click_is_matched_to_what_was_under_the_still_pointer_if_that_read_ended_before_the_press(bool readEndedAfter, string expected)
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("MenuItem", "File") };
        var channel = Channel.CreateUnbounded<HookInput>();
        var recording = CollectAsync(StepRecording.RecordAsync(channel.Reader, app, ct: Ct));

        await channel.Writer.WriteAsync(new MoveInput(10, 10, 0), Ct);
        await app.LookedAtAsync(10, 10);
        await Task.Delay(50, Ct);

        // The app opens a menu as the button goes down, so by the time VERA reads the click, something else covers the item.
        // A read that was still going on at the press may already show that, so it isn't used.
        var pressed = readEndedAfter ? 1 : Environment.TickCount64;
        app[(10, 10)] = new FakeElement("Button", "Close");
        await channel.Writer.WriteAsync(new ClickInput(10, 10, pressed), Ct);
        await channel.Writer.WriteAsync(new ReleaseInput(10, 10, pressed), Ct);
        channel.Writer.Complete();

        (await recording).ShouldBe([new RecordedClick(expected == "File" ? "MenuItem" : "Button", expected)]);
    }

    [Fact]
    public async Task A_right_click_is_written_before_the_menu_item_clicked_after_it()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Document", "Text editor"), [(50, 10)] = new FakeElement("MenuItem", "Select all") };

        var actions = await RecordAsync(app, new RightClickInput(10, 10, 1000), new ClickInput(50, 10, 2000), new ReleaseInput(50, 10, 2050));

        actions.ShouldBe([new RecordedRightClick("Document", "Text editor"), new RecordedClick("MenuItem", "Select all")]);
    }

    [Fact]
    public async Task A_right_click_on_something_with_no_name_is_skipped()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Pane", "") };

        var actions = await RecordAsync(app, new RightClickInput(10, 10));

        actions.ShouldBe([new RecordedSkip("Skipped a right click on a Pane with no name.")]);
    }

    [Fact]
    public async Task Two_quick_clicks_on_the_same_spot_are_one_double_click()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("ListItem", "notes.txt"), [(12, 11)] = new FakeElement("ListItem", "notes.txt") };

        var actions = await RecordAsync(app, new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1080), new ClickInput(12, 11, 1250), new ReleaseInput(12, 11, 1320));

        actions.ShouldBe([new RecordedDoubleClick("ListItem", "notes.txt")]);
    }

    [Fact]
    public async Task A_double_click_on_a_word_in_a_text_area_is_skipped_not_recorded_as_a_click_on_the_area()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Document", "Text editor") };

        var actions = await RecordAsync(app, new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1080), new ClickInput(10, 10, 1250), new ReleaseInput(10, 10, 1320));

        actions.ShouldBe([new RecordedSkip(DoubleClickInText("Document", "Text editor"))]);
    }

    [Theory]
    [InlineData(10, 1600)] // too slow
    [InlineData(30, 1200)] // too far apart
    public async Task Two_clicks_too_slow_or_too_far_apart_stay_two_clicks(int secondX, long secondTime)
    {
        var item = new FakeElement("ListItem", "notes.txt");
        var app = new FakeApp { [(10, 10)] = item, [(30, 10)] = item };

        var actions = await RecordAsync(app, new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1050), new ClickInput(secondX, 10, secondTime), new ReleaseInput(secondX, 10, secondTime + 50));

        actions.ShouldBe([new RecordedClick("ListItem", "notes.txt"), new RecordedClick("ListItem", "notes.txt")]);
    }

    [Fact]
    public async Task Two_quick_clicks_on_different_elements_or_with_unknown_times_stay_two_clicks()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Button", "A"), [(12, 10)] = new FakeElement("Button", "B") };

        var apart = await RecordAsync(app, new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1050), new ClickInput(12, 10, 1100), new ReleaseInput(12, 10, 1150));
        var unknown = await RecordAsync(app, new ClickInput(10, 10), new ReleaseInput(10, 10), new ClickInput(10, 10), new ReleaseInput(10, 10));

        apart.ShouldBe([new RecordedClick("Button", "A"), new RecordedClick("Button", "B")]);
        unknown.ShouldBe([new RecordedClick("Button", "A"), new RecordedClick("Button", "A")]);
    }

    [Fact]
    public async Task A_slower_double_click_speed_set_on_the_system_is_followed()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("ListItem", "notes.txt") };
        HookInput[] slowPair = [new ClickInput(10, 10, 1000), new ReleaseInput(10, 10, 1100), new ClickInput(10, 10, 1700), new ReleaseInput(10, 10, 1800)];

        (await RecordAsync(app, slowPair)).ShouldBe([new RecordedClick("ListItem", "notes.txt"), new RecordedClick("ListItem", "notes.txt")]);
        (await RecordAsync(app, 900, slowPair)).ShouldBe([new RecordedDoubleClick("ListItem", "notes.txt")]);
    }

    [Fact]
    public async Task A_click_held_for_a_second_one_still_comes_before_what_follows_it()
    {
        var search = new FakeElement("Edit", "Search", "cats", "cats dogs");
        var app = new FakeApp { [(10, 10)] = new FakeElement("Button", "Go"), [(50, 10)] = search };

        var actions = await RecordAsync(
            app,
            new ClickInput(10, 10, 1000),
            new ReleaseInput(10, 10, 1050),
            Key("f5"),
            new ClickInput(50, 10, 2000),
            new ReleaseInput(50, 10, 2050),
            new ClickInput(50, 10, 2200),
            new ReleaseInput(50, 10, 2250),
            Key("enter"));

        actions.ShouldBe([
            new RecordedClick("Button", "Go"),
            new RecordedPress("f5"),
            new RecordedSkip(DoubleClickInText("Edit", "Search")),
            new RecordedType("Edit", "Search", "cats dogs"),
            new RecordedPress("enter"),
        ]);
    }

    [Fact]
    public async Task A_held_click_is_written_while_nothing_happens_once_no_second_click_can_follow()
    {
        var app = new FakeApp { [(10, 10)] = new FakeElement("Button", "Go") };
        var channel = Channel.CreateUnbounded<HookInput>();
        await using var recording = StepRecording.RecordAsync(channel.Reader, app, ct: Ct).GetAsyncEnumerator(Ct);

        var now = Environment.TickCount64;
        await channel.Writer.WriteAsync(new ClickInput(10, 10, now), Ct);
        await channel.Writer.WriteAsync(new ReleaseInput(10, 10, now + 50), Ct);

        (await recording.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5), Ct)).ShouldBeTrue();
        recording.Current.ShouldBe(new RecordedClick("Button", "Go"));
        channel.Writer.Complete();
        (await recording.MoveNextAsync()).ShouldBeFalse();
    }

    private static string DoubleClickInText(string role, string name) =>
        $"Skipped a double click in the {role} \"{name}\": VERA can't record which word it selected yet.";

    private static KeyInput Key(string key) => new(key, Ctrl: false, Shift: false, Alt: false);

    private static WheelInput Wheel(int x, int y, double down, double right = 0) => new(x, y, down, right);

    private static Task<List<RecordedAction>> RecordAsync(FakeApp app, params HookInput[] inputs) =>
        RecordAsync(app, StepRecording.DoubleClickMilliseconds, inputs);

    private static async Task<List<RecordedAction>> RecordAsync(FakeApp app, long doubleClick, params HookInput[] inputs)
    {
        var channel = Channel.CreateUnbounded<HookInput>();
        foreach (var input in inputs)
        {
            await channel.Writer.WriteAsync(input, Ct);
        }

        channel.Writer.Complete();
        return await CollectAsync(StepRecording.RecordAsync(channel.Reader, app, doubleClick, Ct));
    }

    private static async Task<List<RecordedAction>> CollectAsync(IAsyncEnumerable<RecordedAction> recording)
    {
        var actions = new List<RecordedAction>();
        await foreach (var action in recording)
        {
            actions.Add(action);
        }

        return actions;
    }

    /// <summary>An element whose text reads as each of <paramref name="texts"/> in turn, then stays at the last: what the tester typed between two reads.</summary>
    private sealed class FakeElement(string role, string name, params string[] texts)
    {
        public string Role { get; } = role;

        public string Name { get; } = name;

        public bool IsPassword { get; init; }

        public bool IsTextArea { get; init; }

        public bool HasSubmenu { get; init; }

        public int TextReads { get; private set; }

        public string? ReadText() => texts.Length == 0 ? null : texts[Math.Min(TextReads++, texts.Length - 1)];
    }

    private sealed class FakeApp : Dictionary<(int X, int Y), FakeElement>, IRecordedElements<FakeElement>
    {
        private readonly ConcurrentQueue<(int X, int Y)> _reads = new();

        public FakeElement? Focused { get; init; }

        /// <summary>Where another app is.</summary>
        public HashSet<(int X, int Y)> Outside { get; } = [];

        public bool IsOver(int x, int y) => !Outside.Contains((x, y));

        public FakeElement? At(int x, int y)
        {
            _reads.Enqueue((x, y));
            return TryGetValue((x, y), out var e) ? e : null;
        }

        /// <summary>Waits until the recorder has read the point (it does so on its own once the pointer is still).</summary>
        public async Task LookedAtAsync(int x, int y)
        {
            for (var i = 0; i < 500 && !_reads.Contains((x, y)); i++)
            {
                await Task.Delay(10, Ct);
            }

            _reads.ShouldContain((x, y));
        }

        public FakeElement? FocusedTextField() => Focused;

        public string Role(FakeElement element) => element.Role;

        public string Name(FakeElement element) => element.Name;

        public bool IsPassword(FakeElement element) => element.IsPassword;

        public bool IsTextArea(FakeElement element) => element.IsTextArea;

        public string? Text(FakeElement element) => element.ReadText();

        public bool HasSubmenu(FakeElement element) => element.HasSubmenu;
    }
}
