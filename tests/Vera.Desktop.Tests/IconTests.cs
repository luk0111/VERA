using System.Reflection;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Vera.Application;
using Vera.Core;
using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.Tests;

[Collection(Ui.Collection)]
public sealed class IconTests : IDisposable
{
    private const int Gap = 12;

    private static readonly PixelPoint Start = new(100, 200);

    private static readonly TestPlan Plan = new(FakeSession.Steps("click Insert"), LookAgain: false, ProposedByVera: true);

    private readonly FakeVera _vera = new();
    private readonly FloatingScreen _screen = new(null!);

    public void Dispose() => _vera.Dispose();

    [Fact]
    public Task A_click_opens() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Release(24, 24);

        icon.Pressed.ShouldBe(1);
        icon.Moved.ShouldBeEmpty();
    });

    [Fact]
    public Task A_drag_moves_and_doesnt_open() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Move(54, 24);
        icon.Release(54, 24);

        icon.Pressed.ShouldBe(0);
        icon.Window.Position.ShouldBe(new PixelPoint(Start.X + 30, Start.Y));
        icon.Moved.ShouldBe([icon.Window.Position]);
    });

    [Fact]
    public Task A_drag_that_ends_where_it_started_doesnt_open() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Move(54, 24);
        // The window followed, so the mouse is now this far left of where it was in it.
        icon.Move(-6, 24);
        icon.Release(24, 24);

        icon.Pressed.ShouldBe(0);
        icon.Window.Position.ShouldBe(Start);
        icon.Moved.ShouldBe([Start]);
    });

    [Fact]
    public Task A_shaky_click_is_still_a_click() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Move(27, 24);
        icon.Release(27, 24);

        icon.Pressed.ShouldBe(1);
        icon.Moved.ShouldBeEmpty();
        icon.Window.Position.ShouldBe(Start);
    });

    [Fact]
    public Task A_drag_the_computer_takes_over_ends_there() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Move(54, 24);
        icon.LoseMouse();

        icon.Moved.ShouldBe([new PixelPoint(Start.X + 30, Start.Y)]);
        icon.Release(54, 24);
        icon.Move(80, 24);

        icon.Pressed.ShouldBe(0);
        icon.Moved.Count.ShouldBe(1);
        icon.Window.Position.ShouldBe(new PixelPoint(Start.X + 30, Start.Y));
    });

    [Fact]
    public Task A_press_the_computer_takes_over_doesnt_open() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.LoseMouse();
        icon.Release(24, 24);

        icon.Pressed.ShouldBe(0);
        icon.Moved.ShouldBeEmpty();
    });

    [Fact]
    public Task The_right_button_neither_opens_nor_drags() => WithIcon(icon =>
    {
        icon.Press(24, 24, MouseButton.Right);
        icon.Move(54, 24, RawInputModifiers.RightMouseButton);
        icon.Release(54, 24, MouseButton.Right);

        icon.Pressed.ShouldBe(0);
        icon.Moved.ShouldBeEmpty();
        icon.Window.Position.ShouldBe(Start);
    });

    [Fact]
    public Task Another_button_during_a_drag_changes_nothing() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Move(54, 24);
        icon.Press(24, 24, MouseButton.Right);
        icon.Release(24, 24, MouseButton.Right);
        icon.Release(24, 24);

        icon.Pressed.ShouldBe(0);
        icon.Moved.ShouldBe([new PixelPoint(Start.X + 30, Start.Y)]);
    });

    // E.g. the button came up over another window while the computer was busy.
    [Fact]
    public Task A_drag_whose_end_was_missed_ends_when_the_mouse_is_back() => WithIcon(icon =>
    {
        icon.Press(24, 24);
        icon.Move(54, 24);
        icon.Move(40, 40, RawInputModifiers.None);
        icon.Move(80, 80, RawInputModifiers.None);

        icon.Pressed.ShouldBe(0);
        icon.Moved.ShouldBe([new PixelPoint(Start.X + 30, Start.Y)]);
        icon.Window.Position.ShouldBe(icon.Moved[0]);
    });

    [Fact]
    public Task Its_menu_has_the_other_things_to_do() => WithIcon(icon =>
    {
        var done = new List<string>();
        icon.Window.OpenVera += (_, _) => done.Add("open");
        icon.Window.OpenFull += (_, _) => done.Add("full");
        icon.Window.HideIcon += (_, _) => done.Add("hide");
        icon.Window.Quit += (_, _) => done.Add("quit");
        var items = icon.Window.Face.ContextMenu!.Items.OfType<MenuItem>().ToList();

        items.Select(i => i.Header).ShouldBe(["Open VERA", "Open full window", "Hide this icon", "Quit VERA"]);
        foreach (var item in items)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        icon.Pressed.ShouldBe(0);
        done.ShouldBe(["open", "full", "hide", "quit"]);
    });

    // As an active window the icon is told when another app is clicked, which closes its menu.
    [Fact]
    public Task Its_menu_closes_when_another_app_is_clicked() => WithIcon(icon =>
    {
        var other = 0;
        icon.Window.OpenVera += (_, _) => other++;
        icon.Window.OpenFull += (_, _) => other++;
        icon.Window.HideIcon += (_, _) => other++;
        icon.Window.Quit += (_, _) => other++;
        var menu = icon.Window.Face.ContextMenu!;
        icon.Window.IsActive.ShouldBeFalse();

        RightClick(icon.Window);
        menu.IsOpen.ShouldBeTrue();
        icon.Window.IsActive.ShouldBeTrue();
        Deactivate(icon.Window);

        menu.IsOpen.ShouldBeFalse();
        icon.Window.IsVisible.ShouldBeTrue();
        icon.Window.Position.ShouldBe(Start);
        icon.Pressed.ShouldBe(0);
        icon.Moved.ShouldBeEmpty();
        other.ShouldBe(0);
    });

    [Fact]
    public Task Its_menu_opens_after_the_app_in_front_could_be_noted() => WithIcon(icon =>
    {
        var before = ZOrder(icon.Window);
        var seen = new List<int>();
        icon.Window.MenuOpening += (_, _) => seen.Add(ZOrder(icon.Window));

        RightClick(icon.Window);

        seen.ShouldBe([before]);
        ZOrder(icon.Window).ShouldBeGreaterThan(before);
    });

    [Theory]
    [InlineData(-1, 300)]
    [InlineData(0, 300)]
    [InlineData(-1, -1)]
    [InlineData(0, -1)]
    public Task Its_menu_is_beside_it(int x, int y) => WithIcon(icon =>
    {
        var screen = icon.Window.Screens.Primary!.WorkingArea;
        icon.Window.Position = new PixelPoint(x < 0 ? screen.Right - 48 : x, y < 0 ? screen.Bottom - 48 : y);

        RightClick(icon.Window);

        var menu = TopLevel.GetTopLevel(icon.Window.Face.ContextMenu).ShouldBeOfType<PopupRoot>();
        var place = new PixelRect(menu.PointToScreen(default), PixelSize.FromSize(menu.ClientSize, 1));
        place.Width.ShouldBeGreaterThan(100);
        place.Intersects(icon.Window.Place).ShouldBeFalse($"{place} covers {icon.Window.Place}");
        screen.Contains(place).ShouldBeTrue($"{place} isn't on {screen}");
    });

    [Fact]
    public Task It_is_faint_until_the_mouse_is_over_it() => Ui.RunAsync(async () =>
    {
        var window = new IconWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.Face.Opacity.ShouldBe(0.35, 0.001);

        window.MouseMove(new Point(24, 24));

        await FlowTests.Until(() => window.Face.Opacity > 0.999);
        window.Close();
    });

    [Fact]
    public Task Its_place_is_where_it_is_on_the_screen() => WithIcon(icon =>
        icon.Window.Place.ShouldBe(new PixelRect(Start, new PixelSize(48, 48))));

    [Fact]
    public async Task Old_settings_files_have_the_icon_on()
    {
        var path = Path.Combine(_vera.FolderPath, "settings.json");
        Directory.CreateDirectory(_vera.FolderPath);
        await File.WriteAllTextAsync(path, """{"SelectedProfile":"local"}""", TestContext.Current.CancellationToken);

        var settings = await new UserSettingsStore(path).LoadAsync(TestContext.Current.CancellationToken);

        settings.FloatingIcon.ShouldBeTrue();
        settings.IconX.ShouldBeNull();
        settings.IconY.ShouldBeNull();
    }

    [Fact]
    public Task A_click_opens_VERA_small_beside_the_icon() => WithVera(async (app, window) =>
    {
        _vera.Front = FakeVera.Word;
        var icon = window.IconShown.ShouldNotBeNull();
        var screen = window.Screens.Primary!.WorkingArea;
        icon.Position.ShouldBe(new PixelPoint(screen.Right - Gap - 48, screen.Y + (screen.Height * 2 / 5)));

        icon.MouseDown(new Point(24, 24), MouseButton.Left);
        icon.MouseUp(new Point(24, 24), MouseButton.Left);
        await FlowTests.Until(() => app.Page is WriteTestViewModel);
        Dispatcher.UIThread.RunJobs();

        window.IsVisible.ShouldBeTrue();
        window.ClientSize.ShouldBe(new Size(420, 640));
        window.Position.ShouldBe(new PixelPoint(icon.Position.X - Gap - 420, icon.Position.Y));
        window.Topmost.ShouldBeTrue();
        window.IconShown.ShouldBeSameAs(icon);
        ((WriteTestViewModel)app.Page!).App.ShouldBe(FakeVera.Word);
        _vera.Session.Asked.ShouldBeEmpty();
    });

    [Fact]
    public Task On_a_screen_with_larger_text_it_is_as_large_as_the_icon() => WithVera(async (_, window) =>
    {
        // The window itself is still on a screen without that.
        var icon = window.IconShown!;
        icon.SetRenderScaling(1.5);
        icon.Place.Width.ShouldBe(72);

        await window.ToggleFromIconAsync();
        Dispatcher.UIThread.RunJobs();

        window.ClientSize.ShouldBe(new Size(420, 640));
        window.Position.ShouldBe(new PixelPoint(icon.Position.X - Gap - 630, window.Screens.Primary!.WorkingArea.Bottom - Gap - 960));
    });

    [Fact]
    public Task A_second_click_hides_it() => WithVera(async (app, window) =>
    {
        _vera.Front = FakeVera.Word;
        await window.ToggleFromIconAsync();
        var (page, place) = (app.Page, window.Position);

        await window.ToggleFromIconAsync();

        window.IsVisible.ShouldBeFalse();
        window.IconShown.ShouldNotBeNull().IsVisible.ShouldBeTrue();
        app.Page.ShouldBeSameAs(page);

        await window.ToggleFromIconAsync();
        Dispatcher.UIThread.RunJobs();
        window.IsVisible.ShouldBeTrue();
        app.Page.ShouldBeSameAs(page);
        (window.Position, window.ClientSize).ShouldBe((place, new Size(420, 640)));
    });

    [Fact]
    public Task Full_window_gives_the_old_size_back() => WithVera(async (app, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        await window.ToggleFromIconAsync();
        var page = app.Page;

        Choose(window, "Open full window");

        ShouldBeFull(window);
        app.Page.ShouldBeSameAs(page);
    });

    [Fact]
    public Task A_hidden_window_comes_back_full_with_the_app_in_front() => WithVera(async (app, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        await window.ToggleFromIconAsync();
        await window.ToggleFromIconAsync();
        _vera.Front = FakeVera.Word;

        Choose(window, "Open full window");

        ShouldBeFull(window);
        app.Page.ShouldBeOfType<WriteTestViewModel>().App.ShouldBe(FakeVera.Word);
    });

    [Theory]
    [InlineData(new[] { WindowState.Maximized }, WindowState.Maximized)]
    [InlineData(new[] { WindowState.Minimized }, WindowState.Normal)]
    [InlineData(new[] { WindowState.Maximized, WindowState.Minimized }, WindowState.Maximized)]
    public Task A_maximized_or_minimized_window_comes_back_as_it_was(WindowState[] before, WindowState after) => WithVera(async (_, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        foreach (var state in before)
        {
            window.WindowState = state;
        }

        await window.ToggleFromIconAsync();
        Dispatcher.UIThread.RunJobs();
        window.WindowState.ShouldBe(WindowState.Normal);
        window.ClientSize.ShouldBe(new Size(420, 640));

        Choose(window, "Open full window");

        window.WindowState.ShouldBe(after);
        ShouldBeFull(window);
    });

    [Fact]
    public Task Full_window_restores_a_minimized_one() => WithVera((_, window) =>
    {
        window.WindowState = WindowState.Maximized;
        window.WindowState = WindowState.Minimized;

        Choose(window, "Open full window");

        window.WindowState.ShouldBe(WindowState.Maximized);
        window.Topmost.ShouldBeFalse();
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_click_on_the_icon_of_a_minimized_small_window_opens_it() => WithVera(async (_, window) =>
    {
        await window.ToggleFromIconAsync();
        window.WindowState = WindowState.Minimized;

        await window.ToggleFromIconAsync();

        window.IsVisible.ShouldBeTrue();
        window.WindowState.ShouldBe(WindowState.Normal);
    });

    [Fact]
    public Task Open_VERA_in_the_menu_never_hides_it() => WithVera(async (app, window) =>
    {
        _vera.Front = FakeVera.Word;
        Choose(window, "Open VERA");
        await FlowTests.Until(() => app.Page is WriteTestViewModel);
        Choose(window, "Open VERA");

        window.IsVisible.ShouldBeTrue();
        window.Width.ShouldBe(420);
        window.Topmost.ShouldBeTrue();
    });

    // With the menu open VERA's icon is in front, so what was there has to be known already.
    [Fact]
    public Task Before_the_menu_opens_VERA_notes_which_app_is_in_front() => WithVera((_, window) =>
    {
        var before = _vera.Noted;

        RightClick(window.IconShown!);

        _vera.Noted.ShouldBe(before + 1);
        Deactivate(window.IconShown!);
        window.IsVisible.ShouldBeTrue();
        window.Topmost.ShouldBeFalse();
        window.ClientSize.ShouldBe(new Size(1040, 720));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Another_click_while_an_app_opens_is_ignored() => WithVera(async (app, window) =>
    {
        _vera.Front = FakeVera.Word;
        var opened = new TaskCompletionSource();
        _vera.Opening = () => opened.Task;
        var opening = window.ToggleFromIconAsync();

        await window.ToggleFromIconAsync();
        window.IsVisible.ShouldBeTrue();
        opened.SetResult();
        await opening;

        window.IsVisible.ShouldBeTrue();
        app.Page.ShouldBeOfType<WriteTestViewModel>();
        await window.ToggleFromIconAsync();
        window.IsVisible.ShouldBeFalse();
    });

    [Theory]
    [InlineData("setup")]
    [InlineData("question")]
    public Task What_has_to_be_done_first_stays_and_the_icon_still_works(string first) => WithVera(async (app, window) =>
    {
        _vera.Front = FakeVera.Word;
        if (first == "setup")
        {
            _vera.Status = new Llm.ConnectionStatus(Llm.ConnectionStatusKind.Unreachable, "Start Ollama.");
            await app.StartAsync();
            app.Page.ShouldBeOfType<SetupViewModel>();
        }
        else
        {
            _ = app.AskAsync("Go ahead?");
        }

        var page = app.Page;
        await window.ToggleFromIconAsync();
        window.Width.ShouldBe(420);
        window.IsVisible.ShouldBeTrue();
        await window.ToggleFromIconAsync();
        window.IsVisible.ShouldBeFalse();
        await window.ToggleFromIconAsync();
        window.IsVisible.ShouldBeTrue();

        app.Page.ShouldBeSameAs(page);
        app.HasQuestion.ShouldBe(first == "question");
    });

    [Fact]
    public Task While_VERA_works_there_is_no_icon() => WithVera(async (app, window) =>
    {
        _vera.Front = FakeVera.Word;
        var reply = new TaskCompletionSource<StepProposal>();
        var icons = new List<IconWindow?>();
        _vera.Session.Write = (_, _) =>
        {
            icons.Add(window.IconShown);
            return reply.Task;
        };
        await window.ToggleFromIconAsync();
        var (icon, place, iconPlace) = (window.IconShown!, window.Position, window.IconShown!.Position);
        var write = (WriteTestViewModel)app.Page!;
        write.Text = "insert a rectangle";

        // Changed by hand meanwhile.
        window.Position = new PixelPoint(5, 5);
        window.WindowState = WindowState.Maximized;

        var making = write.MakeStepsCommand.RunAsync();
        await FlowTests.Until(() => icons.Count > 0);
        icons.ShouldBe([null]);
        icon.IsVisible.ShouldBeFalse();
        window.IsVisible.ShouldBeFalse();

        reply.SetResult(new StepProposal("", Plan.Steps));
        await making;
        Dispatcher.UIThread.RunJobs();
        app.Page.ShouldBeOfType<StepsViewModel>();
        window.IconShown.ShouldNotBeNull().Position.ShouldBe(iconPlace);
        ShouldBeSmallAt(window, place);
        window.WindowState.ShouldBe(WindowState.Normal);
    });

    [Theory]
    [InlineData(true, WindowState.Normal, WindowState.Normal)]
    [InlineData(false, WindowState.Normal, WindowState.Normal)]
    [InlineData(false, WindowState.Normal, WindowState.Maximized)]
    [InlineData(false, WindowState.Maximized, WindowState.Normal)]
    public Task After_a_test_the_window_is_as_it_was(bool small, WindowState set, WindowState byHand) => WithVera(async (app, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        window.WindowState = set;
        SetByHand(window, byHand);
        var shown = new List<WindowState>();
        window.Opened += (_, _) => shown.Add(ShownAs(window));
        var icons = new List<IconWindow?>();
        var ends = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, _) =>
        {
            icons.Add(window.IconShown);
            await ends.Task;
            return FakeSession.Passed(plan);
        };
        if (small)
        {
            await window.ToggleFromIconAsync();
        }

        var (place, iconPlace) = (window.Position, window.IconShown!.Position);

        app.RunTest(_vera.Session, "insert", Plan);
        window.IconShown.ShouldBeNull();
        ends.SetResult();
        await FlowTests.Until(() => app.Page is ResultViewModel);
        Dispatcher.UIThread.RunJobs();

        icons.ShouldBe([null]);
        window.IconShown.ShouldNotBeNull().Position.ShouldBe(iconPlace);
        shown.ShouldBe([byHand]);
        window.WindowState.ShouldBe(byHand);
        if (small)
        {
            ShouldBeSmallAt(window, place);
        }
        else
        {
            ShouldBeFull(window);
        }
    });

    [Theory]
    [InlineData("made", false)]
    [InlineData("made", true)]
    [InlineData("shown", false)]
    [InlineData("shown", true)]
    public Task When_the_floating_window_cant_open_everything_is_back(string when, bool small) => WithVera(async (app, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        SetByHand(window, WindowState.Maximized);
        if (small)
        {
            await window.ToggleFromIconAsync();
        }

        var (place, iconPlace) = (window.Position, window.IconShown!.Position);
        FloatingWindow? floating = null;
        using (when == "made"
            ? StyledElement.DataContextProperty.Changed.AddClassHandler<FloatingWindow>((_, _) => throw new InvalidOperationException("No window"))
            : Window.WindowOpenedEvent.AddClassHandler<FloatingWindow>((opened, _) =>
            {
                floating = opened;
                window.IsVisible.ShouldBeFalse();
                throw new InvalidOperationException("No window");
            }))
        {
            Should.Throw<InvalidOperationException>(() => app.RunTest(_vera.Session, "insert", Plan)).Message.ShouldBe("No window");
        }

        Dispatcher.UIThread.RunJobs();
        (floating is null).ShouldBe(when == "made");
        floating?.TryGetPlatformHandle().ShouldBeNull();
        _screen.Window.ShouldBeNull();
        window.IconShown.ShouldNotBeNull().IsVisible.ShouldBeTrue();
        window.IconShown!.Position.ShouldBe(iconPlace);
        if (small)
        {
            ShouldBeSmallAt(window, place);
        }
        else
        {
            ShouldBeFull(window);
            window.WindowState.ShouldBe(WindowState.Maximized);
        }

        // And the next test can be followed again. It ends only once that was seen.
        var ends = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, _) =>
        {
            await ends.Task;
            return FakeSession.Passed(plan);
        };
        app.RunTest(_vera.Session, "insert", Plan);
        _screen.Window.ShouldNotBeNull();
        ends.SetResult();
        await FlowTests.Until(() => app.Page is ResultViewModel);
        Dispatcher.UIThread.RunJobs();
        window.IsVisible.ShouldBeTrue();
    });

    // Windows opens a window that was hidden while maximized at the place it had before that, whatever place was set meanwhile.
    [Theory]
    [InlineData("Open full window")]
    [InlineData("Hide this icon")]
    [InlineData("a click")]
    public Task A_small_window_maximized_and_hidden_opens_at_the_right_place(string how) => WithVera(async (_, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        await window.ToggleFromIconAsync();
        var place = window.Position;
        SetByHand(window, WindowState.Maximized);
        await window.ToggleFromIconAsync();
        window.Opened += (_, _) => window.Position = new PixelPoint(5, 5);

        if (how == "a click")
        {
            await window.ToggleFromIconAsync();
            ShouldBeSmallAt(window, place);
        }
        else
        {
            Choose(window, how);
            ShouldBeFull(window);
        }

        window.WindowState.ShouldBe(WindowState.Normal);
    });

    [Theory]
    [InlineData("full")]
    [InlineData("small")]
    [InlineData("hidden")]
    public Task Without_the_icon_closed_from_outside_VERA_can_still_be_reached(string before) => WithVera(async (_, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        for (var clicks = before switch { "full" => 0, "small" => 1, _ => 2 }; clicks > 0; clicks--)
        {
            await window.ToggleFromIconAsync();
        }

        var icon = window.IconShown!;
        icon.Close();
        Dispatcher.UIThread.RunJobs();

        window.IconShown.ShouldNotBeSameAs(icon);
        ShouldBeFull(window);
    });

    [Fact]
    public Task An_icon_closed_because_the_computer_shuts_down_opens_nothing() => WithVera(async (_, window) =>
    {
        await window.ToggleFromIconAsync();
        await window.ToggleFromIconAsync();

        Ui.Close(window.IconShown!);

        window.IconShown.ShouldBeNull();
        window.IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task Turned_off_there_is_no_icon()
    {
        _vera.Settings = new UserSettings(FloatingIcon: false);
        return WithVera(async (app, window) =>
        {
            window.IconShown.ShouldBeNull();

            await app.SettingsCommand.RunAsync();
            Dispatcher.UIThread.RunJobs();
            Box(window).IsChecked = true;

            window.IconShown.ShouldNotBeNull().IsVisible.ShouldBeTrue();
            _vera.Settings.FloatingIcon.ShouldBeTrue();

            Box(window).IsChecked = false;
            window.IconShown.ShouldBeNull();
            _vera.Settings.FloatingIcon.ShouldBeFalse();
        });
    }

    [Fact]
    public Task Hidden_from_its_menu_the_icon_is_off_in_open_settings_too() => WithVera(async (app, window) =>
    {
        await app.SettingsCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        Box(window).IsChecked.ShouldBe(true);

        Choose(window, "Hide this icon");

        window.IconShown.ShouldBeNull();
        Box(window).IsChecked.ShouldBe(false);
        _vera.Settings.FloatingIcon.ShouldBeFalse();
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Without_the_icon_VERA_is_a_normal_window_again(bool hidden) => WithVera(async (app, window) =>
    {
        window.Position = new PixelPoint(37, 51);
        await window.ToggleFromIconAsync();
        if (hidden)
        {
            await window.ToggleFromIconAsync();
            Choose(window, "Hide this icon");
        }
        else
        {
            app.FloatingIcon = false;
        }

        window.IconShown.ShouldBeNull();
        ShouldBeFull(window);
    });

    [Fact]
    public Task The_place_it_is_dragged_to_is_kept() => WithVera(async (app, window) =>
    {
        var icon = window.IconShown!;
        icon.MouseDown(new Point(24, 24), MouseButton.Left);
        icon.MouseMove(new Point(-476, 24), RawInputModifiers.LeftMouseButton);
        icon.MouseUp(new Point(24, 24), MouseButton.Left);

        var place = icon.Position;
        place.X.ShouldBe(window.Screens.Primary!.WorkingArea.Right - Gap - 48 - 500);
        (_vera.Settings.IconX, _vera.Settings.IconY).ShouldBe((place.X, place.Y));
        window.IsVisible.ShouldBeTrue();
        window.Topmost.ShouldBeFalse();

        app.RunTest(_vera.Session, "insert", Plan);
        await FlowTests.Until(() => app.Page is ResultViewModel);
        window.IconShown.ShouldNotBeNull().Position.ShouldBe(place);
    });

    [Fact]
    public Task A_place_on_a_screen_that_is_gone_is_moved_onto_one()
    {
        _vera.Settings = new UserSettings(IconX: 9000, IconY: 300);
        return WithVera((_, window) =>
        {
            window.IconShown!.Position.ShouldBe(new PixelPoint(window.Screens.Primary!.WorkingArea.Right - 48, 300));
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("X")]
    [InlineData("X on the small window")]
    [InlineData("Quit VERA")]
    public Task Closing_VERA_closes_the_icon(string how) => WithVera(async (_, window) =>
    {
        var (icon, closed) = (window.IconShown!, new List<string>());
        icon.Closed += (_, _) => closed.Add("icon");
        window.Closed += (_, _) => closed.Add("window");
        if (how != "X")
        {
            await window.ToggleFromIconAsync();
        }

        if (how == "Quit VERA")
        {
            await window.ToggleFromIconAsync(); // Hidden
            closed.ShouldBeEmpty();
            Choose(window, how);
        }
        else
        {
            window.Close();
        }

        closed.Order().ShouldBe(["icon", "window"]);
        window.IconShown.ShouldBeNull();
    });

    // As when the computer shuts down. Else VERA asks first: see CloseTests.
    [Fact]
    public Task Closing_VERA_during_a_test_stops_it_and_leaves_no_icon() => WithVera(async (app, window) =>
    {
        var stopped = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct).ContinueWith(_ => stopped.SetResult(), TaskScheduler.Default);
            return FakeSession.Passed(plan) with { StoppedByTester = true };
        };
        await window.ToggleFromIconAsync();
        app.RunTest(_vera.Session, "insert", Plan);

        Ui.Close(window);

        await stopped.Task;
        await FlowTests.Until(() => app.Page is ResultViewModel);
        Dispatcher.UIThread.RunJobs();
        window.IconShown.ShouldBeNull();
        window.IsVisible.ShouldBeFalse();
    });

    [Fact]
    public Task While_the_icon_shows_VERA_notes_which_app_is_in_front() => WithVera(async (_, _) =>
        await FlowTests.Until(() => _vera.Noted > 0));

    [Fact]
    public Task Without_the_icon_VERA_doesnt_note_which_app_is_in_front()
    {
        _vera.Settings = new UserSettings(FloatingIcon: false);
        return WithVera(async (app, _) =>
        {
            await app.WriteTestAsync(FakeVera.Word);

            await UntilTicks(app.Page!, nameof(WriteTestViewModel.Working));

            _vera.Noted.ShouldBe(0);
        });
    }

    [Fact]
    public Task During_a_test_VERA_doesnt_note_which_app_is_in_front() => WithVera(async (app, _) =>
    {
        var goOn = new TaskCompletionSource();
        _vera.Session.Run = async (plan, _, _) =>
        {
            await goOn.Task;
            return FakeSession.Passed(plan);
        };
        app.RunTest(_vera.Session, "insert", Plan);
        var before = _vera.Noted;

        await UntilTicks(app.Page!, nameof(RunViewModel.Activity));

        _vera.Noted.ShouldBe(before);
        goOn.SetResult();
        await FlowTests.Until(() => _vera.Noted > before);
    });

    // Each second the window has the page say again what VERA does, after it looked which app is in front.
    private static async Task UntilTicks(ObservableObject page, string says)
    {
        var ticks = 0;
        page.PropertyChanged += (_, e) => ticks += e.PropertyName == says ? 1 : 0;
        await FlowTests.Until(() => ticks > 1);
    }

    // Avalonia only learns of what the tester does with the title bar; the state it opens the window with next stays as it was last set.
    private static void SetByHand(Window window, WindowState state)
    {
        var native = Native(window);
        ((Action<WindowState>)native.GetType().GetProperty("WindowStateChanged")!.GetValue(native)!)(state);
    }

    private static WindowState ShownAs(Window window)
    {
        var native = Native(window);
        return (WindowState)native.GetType().GetProperty("WindowState")!.GetValue(native)!;
    }

    private static object Native(Window window) =>
        typeof(TopLevel).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(window)!;

    private Task WithVera(Func<AppViewModel, MainWindow, Task> test) => Ui.RunAsync(async () =>
    {
        var app = _vera.NewApp();
        await app.StartAsync();
        var window = new MainWindow(app, _ => null, _screen);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await test(app, window);
        }
        finally
        {
            Ui.Close(window);
        }
    });

    // Really opened, as VERA may close the icon under its own menu.
    internal static void Choose(MainWindow window, string item)
    {
        var icon = window.IconShown!;
        var menu = icon.Face.ContextMenu!;
        RightClick(icon);
        menu.IsOpen.ShouldBeTrue();
        menu.Items.OfType<MenuItem>().Single(i => i.Header as string == item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static void RightClick(IconWindow icon)
    {
        icon.MouseDown(new Point(24, 24), MouseButton.Right);
        icon.MouseUp(new Point(24, 24), MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
    }

    // Another app's window was clicked.
    private static void Deactivate(Window window)
    {
        var native = Native(window);
        ((Action)native.GetType().GetProperty("Deactivated")!.GetValue(native)!)();
        Dispatcher.UIThread.RunJobs();
    }

    // Higher each time the window is activated.
    private static int ZOrder(Window window)
    {
        var native = Native(window);
        return (int)native.GetType().GetProperty("ZOrder")!.GetValue(native)!;
    }

    private static CheckBox Box(MainWindow window) =>
        window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content as string == "Show VERA's icon over other apps");

    private static void ShouldBeFull(MainWindow window)
    {
        window.IsVisible.ShouldBeTrue();
        window.Topmost.ShouldBeFalse();
        window.Position.ShouldBe(new PixelPoint(37, 51));
        window.ClientSize.ShouldBe(new Size(1040, 720));
    }

    private static void ShouldBeSmallAt(MainWindow window, PixelPoint place)
    {
        window.IsVisible.ShouldBeTrue();
        window.Topmost.ShouldBeTrue();
        window.Position.ShouldBe(place);
        window.ClientSize.ShouldBe(new Size(420, 640));
    }

    private static Task WithIcon(Action<Held> test) => Ui.RunAsync(() =>
    {
        var held = new Held();
        test(held);
        held.Window.Close();
        return Task.CompletedTask;
    });

    /// <summary>An icon on the screen, what it raised, and a mouse to use on it.</summary>
    private sealed class Held
    {
        private IPointer? _pointer;

        public Held()
        {
            Window = new IconWindow { Position = Start };
            Window.Pressed += (_, _) => Pressed++;
            Window.Moved += (_, to) => Moved.Add(to);
            Window.Face.PointerPressed += (_, e) => _pointer = e.Pointer;
            Window.Show();
            Window.Position = Start;
            Dispatcher.UIThread.RunJobs();
        }

        public IconWindow Window { get; }

        public int Pressed { get; private set; }

        public List<PixelPoint> Moved { get; } = [];

        public void Press(int x, int y, MouseButton button = MouseButton.Left) => Window.MouseDown(new Point(x, y), button);

        public void Move(int x, int y, RawInputModifiers held = RawInputModifiers.LeftMouseButton) => Window.MouseMove(new Point(x, y), held);

        public void Release(int x, int y, MouseButton button = MouseButton.Left) => Window.MouseUp(new Point(x, y), button);

        public void LoseMouse() => _pointer!.Capture(null);
    }
}
