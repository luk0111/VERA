using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;
using Vera.Llm;

namespace Vera.Desktop.Tests;

/// <summary>The keys that press the buttons.</summary>
[Collection(Ui.Collection)]
public sealed class ShortcutTests : IDisposable
{
    private const string Text = "Insert a rectangle";

    private readonly FakeVera _vera = new();
    private readonly AppViewModel _app;

    // Whether the last key press was taken, so that nothing else gets it.
    private bool _taken;

    public ShortcutTests() => _app = _vera.NewApp();

    public void Dispose() => _vera.Dispose();

    [Theory]
    [InlineData(Key.Enter, KeyModifiers.Control, KeyModifiers.Control, "Go")]
    [InlineData(Key.S, KeyModifiers.Control, KeyModifiers.Control, "Save")]
    [InlineData(Key.N, KeyModifiers.Control, KeyModifiers.Control, "NewTest")]
    [InlineData(Key.F, KeyModifiers.Control, KeyModifiers.Control, "Search")]
    [InlineData(Key.Enter, KeyModifiers.Meta, KeyModifiers.Meta, "Go")]
    [InlineData(Key.S, KeyModifiers.Meta, KeyModifiers.Meta, "Save")]
    [InlineData(Key.S, KeyModifiers.Control, KeyModifiers.Meta, null)]
    [InlineData(Key.S, KeyModifiers.Meta, KeyModifiers.Control, null)]
    [InlineData(Key.S, KeyModifiers.Control | KeyModifiers.Alt, KeyModifiers.Control, null)]
    [InlineData(Key.S, KeyModifiers.Control | KeyModifiers.Shift, KeyModifiers.Control, null)]
    [InlineData(Key.S, KeyModifiers.None, KeyModifiers.Control, null)]
    [InlineData(Key.T, KeyModifiers.Control, KeyModifiers.Control, null)]
    public void On_a_Mac_it_is_Cmd(Key key, KeyModifiers held, KeyModifiers command, string? does) =>
        Shortcuts.Find(key, held, command)?.ToString().ShouldBe(does);

    [Fact]
    public Task Ctrl_Enter_makes_the_steps() => ShowAsync(async window =>
    {
        var steps = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => steps.Task;
        var write = await WritingAsync(Text);
        CursorIn(window, "What");

        Press(window, PhysicalKey.Enter);

        _taken.ShouldBeTrue();
        write.Text.ShouldBe(Text);
        await FlowTests.Until(() => _vera.Session.Asked.Count == 1);
        _vera.Session.Asked.ShouldBe([Text]);
        steps.SetResult(new StepProposal("", FakeSession.Steps("click Insert")));
        await FlowTests.Until(() => _app.Page is StepsViewModel);
    });

    // Also what was just typed in a step.
    [Fact]
    public Task Ctrl_Enter_runs_the_test() => ShowAsync(async window =>
    {
        ShowSteps();
        CursorIn(window, "click Insert");
        window.KeyTextInput(" tab");

        await FlowTests.RunToEndAsync(_app, () => Press(window, PhysicalKey.Enter));

        _taken.ShouldBeTrue();
        _vera.Session.Plans.ShouldHaveSingleItem().Steps.Select(s => s.ToString()).ShouldBe(["click Insert tab", "expect the rectangle"]);
    });

    [Fact]
    public Task Ctrl_S_saves() => ShowAsync(async window =>
    {
        var write = await WritingAsync(Text);
        CursorIn(window, "What");

        Press(window, PhysicalKey.S);

        _taken.ShouldBeTrue();
        _app.Question.ShouldNotBeNull().Text.ShouldBe("Name this test");
        _app.Question.Close(Reply.Yes);
        await FlowTests.Until(() => write.SavedNote is not null);
        (_vera.Saved.List().ShouldHaveSingleItem().What, write.Text).ShouldBe((Text, Text));
    });

    [Fact]
    public Task A_button_that_is_off_leaves_the_key_alone() => ShowAsync(async window =>
    {
        await WritingAsync("");
        CursorIn(window, "What");

        Press(window, PhysicalKey.S);

        (_taken, _app.HasQuestion).ShouldBe((false, false));
    });

    [Fact]
    public Task Ctrl_N_asks_and_starts_a_new_test() => ShowAsync(async window =>
    {
        var write = await WritingAsync(Text);
        CursorIn(window, "What");

        Press(window, PhysicalKey.N);

        _taken.ShouldBeTrue();
        _app.Question.ShouldNotBeNull().Text.ShouldBe("Save this test before you leave it?");
        _app.Page.ShouldBeSameAs(write);
        _app.Question.Close(Reply.No);
        await FlowTests.Until(() => _app.Page is PickAppViewModel);
    });

    [Theory]
    [InlineData("front")]
    [InlineData("saved")]
    [InlineData("past")]
    [InlineData("settings")]
    public Task Ctrl_N_starts_a_test_from_any_page_with_the_menu_and_the_front_page(string from) => ShowAsync(async window =>
    {
        await _app.StartAsync();
        if (from != "front")
        {
            await (from switch { "saved" => _app.SavedCommand, "past" => _app.PastCommand, _ => _app.SettingsCommand }).RunAsync();
        }

        Press(window, PhysicalKey.N);

        _app.Page.ShouldBeOfType<PickAppViewModel>();
    });

    [Fact]
    public Task Ctrl_N_from_settings_with_a_model_that_doesnt_answer_leads_to_the_setup() => ShowAsync(async window =>
    {
        await _app.StartAsync();
        _vera.Status = new ConnectionStatus(ConnectionStatusKind.Unreachable, "No answer");
        await _app.SettingsCommand.RunAsync();
        var setup = ((SettingsViewModel)_app.Page!).Setup;
        await FlowTests.Until(() => setup is { IsReady: false, Model.IsChecking: false });

        Press(window, PhysicalKey.N);

        _app.Page.ShouldBeSameAs(setup);
    });

    [Fact]
    public Task Ctrl_F_goes_to_the_search() => ShowAsync(async window =>
    {
        _vera.Saved.Save(new SavedTest("Rectangle", "Word", DateTimeOffset.Now, Text));
        _app.Show(new SavedTestsViewModel(_app));
        Dispatcher.UIThread.RunJobs();
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "SearchBox");
        box.IsEffectivelyVisible.ShouldBeFalse();

        Press(window, PhysicalKey.F);

        _taken.ShouldBeTrue();
        (box.IsEffectivelyVisible, box.IsFocused).ShouldBe((true, true));

        // Again, from somewhere else on the page.
        window.KeyTextInput("rect");
        window.FocusManager!.Focus(null);
        Press(window, PhysicalKey.F);
        (box.IsFocused, box.SelectedText).ShouldBe((true, "rect"));
    });

    // ș and ț are typed with AltGr, which is Ctrl and Alt.
    [Fact]
    public Task AltGr_types() => ShowAsync(async window =>
    {
        var write = await WritingAsync(Text);
        CursorIn(window, "What");

        foreach (var key in new[] { PhysicalKey.S, PhysicalKey.N, PhysicalKey.Enter })
        {
            Press(window, key, RawInputModifiers.Control | RawInputModifiers.Alt);
            // The box takes Enter for itself, with or without VERA.
            (_taken && key != PhysicalKey.Enter).ShouldBeFalse();
        }

        (_app.HasQuestion, _app.Page, _vera.Session.Asked.Count).ShouldBe((false, write, 0));
    });

    [Fact]
    public Task Nothing_happens_under_a_question() => ShowAsync(async window =>
    {
        var write = await WritingAsync(Text);
        var asking = _app.AskAsync("Sure?");

        // Not Enter: that presses the answer that has the keyboard, as it always did.
        foreach (var key in new[] { PhysicalKey.S, PhysicalKey.N, PhysicalKey.F })
        {
            Press(window, key);
        }

        (_app.Page, _app.Question!.Text, _vera.Session.Asked.Count).ShouldBe((write, "Sure?", 0));
        Enum.GetValues<Shortcut>().Select(_app.Do).ShouldAllBe(done => !done);
        _app.Question.Close(Reply.No);
        await asking;
    });

    [Fact]
    public Task Nothing_happens_during_a_run() => Ui.RunAsync(async () =>
    {
        var ends = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, _) =>
        {
            await ends.Task;
            return FakeSession.Passed(plan);
        };
        _app.RunTest(_vera.Session, Text, new TestPlan(FakeSession.Steps("click Insert"), LookAgain: false, ProposedByVera: true));
        var run = _app.Page.ShouldBeOfType<RunViewModel>();

        Enum.GetValues<Shortcut>().Select(_app.Do).ShouldAllBe(done => !done);

        (_app.Page, _app.HasQuestion).ShouldBe((run, false));
        ends.SetResult();
        await run.Ended;
    });

    [Fact]
    public Task Nothing_happens_while_VERA_writes_the_steps() => Ui.RunAsync(async () =>
    {
        var steps = new TaskCompletionSource<StepProposal>();
        _vera.Session.Write = (_, _) => steps.Task;
        var write = await WritingAsync(Text);
        var making = write.MakeStepsCommand.RunAsync();

        Enum.GetValues<Shortcut>().Select(_app.Do).ShouldAllBe(done => !done);

        (_app.Page, _app.HasQuestion).ShouldBe((write, false));
        steps.SetResult(new StepProposal("Which document?", []));
        await making;
    });

    [Fact]
    public Task A_key_held_down_does_it_once() => ShowAsync(async window =>
    {
        await _app.StartAsync();
        Down(window, PhysicalKey.N);
        var first = _app.Page.ShouldBeOfType<PickAppViewModel>();

        Down(window, PhysicalKey.N);
        (_taken, _app.Page).ShouldBe((true, first));

        window.KeyReleaseQwerty(PhysicalKey.N, RawInputModifiers.Control);
        Down(window, PhysicalKey.N);
        _app.Page.ShouldBeOfType<PickAppViewModel>().ShouldNotBeSameAs(first);
    });

    // The window goes away for a run, and never hears that the key came up.
    [Fact]
    public Task A_key_let_go_while_the_window_was_away_works_again() => ShowAsync(async window =>
    {
        await _app.StartAsync();
        Down(window, PhysicalKey.N);
        var first = _app.Page.ShouldBeOfType<PickAppViewModel>();

        window.Hide();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Down(window, PhysicalKey.N);

        _app.Page.ShouldBeOfType<PickAppViewModel>().ShouldNotBeSameAs(first);
    });

    // A repeat is never acted on, also when the first press went to the button that had the keyboard.
    [Fact]
    public Task A_key_held_after_answering_a_question_does_nothing() => ShowAsync(async window =>
    {
        ShowSteps();
        var asking = _app.AskAsync("Sure?");
        Dispatcher.UIThread.RunJobs();

        Down(window, PhysicalKey.Enter);
        _app.HasQuestion.ShouldBeFalse();
        await asking;
        Down(window, PhysicalKey.Enter);

        (_taken, _vera.Session.Plans.Count, _app.Page is StepsViewModel).ShouldBe((true, 0, true));
    });

    // A Mac may not say that a letter came up while Cmd was held.
    [Theory]
    [InlineData(PhysicalKey.ControlLeft)]
    [InlineData(PhysicalKey.ControlRight)]
    public Task Letting_go_of_the_modifier_lets_the_key_work_again(PhysicalKey modifier) => ShowAsync(async window =>
    {
        await _app.StartAsync();
        Down(window, PhysicalKey.N);
        var first = _app.Page.ShouldBeOfType<PickAppViewModel>();

        window.KeyReleaseQwerty(modifier, RawInputModifiers.None);
        Down(window, PhysicalKey.N);

        _app.Page.ShouldBeOfType<PickAppViewModel>().ShouldNotBeSameAs(first);
    });

    // Else the box would get a new line from the keys that press its button.
    [Fact]
    public Task Ctrl_Enter_never_types_in_the_box() => ShowAsync(async window =>
    {
        var write = await WritingAsync(Text);

        // The app was closed and opened again: while VERA opens it, the button is off and the box still takes what is typed.
        var opens = new TaskCompletionSource();
        _vera.Opening = () => opens.Task;
        _vera.Running[0] = FakeVera.Word with { ProcessId = 9 };
        var making = write.MakeStepsCommand.RunAsync();
        CursorIn(window, "What");

        Press(window, PhysicalKey.Enter);

        (_taken, write.Text, _vera.Session.Asked.Count).ShouldBe((true, Text, 0));
        opens.SetResult();
        await making;
    });

    [Fact]
    public Task No_shortcut_does_anything_while_a_step_is_dragged() => ShowAsync(window =>
    {
        ShowSteps();
        var steps = _app.Page;
        var number = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "1.");
        var at = number.TranslatePoint(new Point(number.Bounds.Width / 2, number.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left);

        foreach (var key in new[] { PhysicalKey.Enter, PhysicalKey.S, PhysicalKey.N, PhysicalKey.F })
        {
            Press(window, key);
            // The page has a Go button, so its keys are never left to anything else.
            _taken.ShouldBe(key == PhysicalKey.Enter);
        }

        (_app.HasQuestion, _app.Page, _vera.Session.Plans.Count).ShouldBe((false, steps, 0));

        window.MouseUp(at, MouseButton.Left);
        Press(window, PhysicalKey.S);
        _app.Question.ShouldNotBeNull().Close(Reply.No);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_tips_of_the_buttons_name_the_keys() => ShowAsync(async window =>
    {
        object? Tip(string button) => ToolTip.GetTip(window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == button));

        await WritingAsync(Text);
        Dispatcher.UIThread.RunJobs();
        (Tip("Make the steps"), Tip("Save")).ShouldBe(("Ctrl+Enter", "Ctrl+S"));

        ShowSteps();
        (Tip("Run the test"), Tip("Save")).ShouldBe(("Ctrl+Enter", "Ctrl+S"));

        _app.Show(new ResultViewModel(_app, new PastTest(Text, "Word", DateTimeOffset.Now, "Passed", [new PastStep("click Insert", "Done", null, null)], true), _vera.Session));
        Dispatcher.UIThread.RunJobs();
        (Tip("Save"), Tip("Test something else")).ShouldBe(("Ctrl+S", "Ctrl+N"));

        _vera.Saved.Save(new SavedTest("Rectangle", "Word", DateTimeOffset.Now, Text));
        await _app.SavedCommand.RunAsync();
        _app.Question?.Close(Reply.No);
        Dispatcher.UIThread.RunJobs();
        ToolTip.GetTip(window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "SearchBox")).ShouldBe("Ctrl+F");
    });

    private Task ShowAsync(Func<MainWindow, Task> check) => Ui.RunAsync(async () =>
    {
        var window = new MainWindow(_app, _ => null);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => _taken = e.Handled, RoutingStrategies.Bubble, handledEventsToo: true);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await check(window);
        }
        finally
        {
            Ui.Close(window);
            Dispatcher.UIThread.RunJobs();
        }
    });

    private async Task<WriteTestViewModel> WritingAsync(string text)
    {
        await _app.WriteTestAsync(FakeVera.Word);
        var write = (WriteTestViewModel)_app.Page!;
        write.Text = text;
        Dispatcher.UIThread.RunJobs();
        return write;
    }

    private void ShowSteps()
    {
        _app.Show(new StepsViewModel(_app, _vera.Session, Text, new TestPlan(FakeSession.Steps("click Insert", "expect the rectangle"), LookAgain: false, ProposedByVera: true)));
        Dispatcher.UIThread.RunJobs();
    }

    // With the cursor at the end of the box of that name, or with that text.
    private static void CursorIn(MainWindow window, string which)
    {
        Dispatcher.UIThread.RunJobs();
        var box = window.GetVisualDescendants().OfType<TextBox>().First(b => b.Name == which || b.Text == which);
        box.Focus();
        box.CaretIndex = box.Text?.Length ?? 0;
    }

    private static void Down(Window window, PhysicalKey key, RawInputModifiers held = RawInputModifiers.Control)
    {
        window.KeyPressQwerty(key, held);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, PhysicalKey key, RawInputModifiers held = RawInputModifiers.Control)
    {
        Down(window, key, held);
        window.KeyReleaseQwerty(key, held);
        Dispatcher.UIThread.RunJobs();
    }
}
