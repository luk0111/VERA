using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

using Vera.Application;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

[Collection(Ui.Collection)]
public sealed class IconTests : IDisposable
{
    private static readonly PixelPoint Start = new(100, 200);

    private readonly FakeVera _vera = new();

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
    public Task Its_menu_has_the_other_things_to_do() => WithIcon(icon =>
    {
        var done = new List<string>();
        icon.Window.OpenFull += (_, _) => done.Add("full");
        icon.Window.HideIcon += (_, _) => done.Add("hide");
        icon.Window.Quit += (_, _) => done.Add("quit");
        var items = icon.Window.Face.ContextMenu!.Items.OfType<MenuItem>().ToList();

        items.Select(i => i.Header).ShouldBe(["Open VERA", "Open full window", "Hide this icon", "Quit VERA"]);
        foreach (var item in items)
        {
            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        }

        icon.Pressed.ShouldBe(1);
        done.ShouldBe(["full", "hide", "quit"]);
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
    public Task The_icon_can_be_turned_off_in_the_settings() => Ui.RunAsync(() =>
    {
        var settings = new SettingsViewModel(_vera.NewApp());
        settings.FloatingIcon.ShouldBeTrue();

        settings.FloatingIcon = false;

        _vera.Settings.FloatingIcon.ShouldBeFalse();
        return Task.CompletedTask;
    });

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
