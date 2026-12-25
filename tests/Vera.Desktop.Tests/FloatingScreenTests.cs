using Microsoft.Extensions.DependencyInjection;

using SkiaSharp;

using Vera.Core;
using Vera.Desktop.Services;
using Vera.Input;

namespace Vera.Desktop.Tests;

public sealed class FloatingScreenTests
{
    private readonly Desk _desk = new();
    private readonly FloatingScreen _screen;

    public FloatingScreenTests() => _screen = new FloatingScreen(_desk) { Window = _desk };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_window_the_computer_leaves_out_stays_visible_and_is_in_no_picture()
    {
        _desk.CanLeaveOut = true;

        HasWindow(await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct)).ShouldBeFalse();
        _desk.Hidden = 0;
        HasWindow(await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct)).ShouldBeFalse();

        _desk.Hidden.ShouldBe(0); // No blinking after the check.
        _desk.IsShown.ShouldBeTrue();
    }

    [Fact]
    public async Task A_window_the_computer_shows_anyway_is_hidden_for_every_picture()
    {
        _desk.CanLeaveOut = false;

        HasWindow(await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct)).ShouldBeFalse();
        HasWindow(await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct)).ShouldBeFalse();

        _desk.IsShown.ShouldBeTrue();
    }

    // E.g. only the wallpaper: the window isn't in it, but neither is the app.
    [Fact]
    public async Task A_wrong_picture_under_the_window_is_not_used()
    {
        (_desk.CanLeaveOut, _desk.WrongWhenLeftOut) = (true, true);

        var picture = await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct);

        ColorAt(picture, 100, 100).ShouldBe(SKColors.White);
    }

    [Fact]
    public async Task A_check_that_fails_hides_the_window_and_the_test_goes_on()
    {
        (_desk.CanLeaveOut, _desk.FailsWhenLeftOut) = (true, true);

        HasWindow(await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct)).ShouldBeFalse();

        _desk.IsShown.ShouldBeTrue();
    }

    // The check ran for a window that was closed meanwhile; the new one may not be left out at all.
    [Fact]
    public async Task A_new_window_is_checked_again_even_when_the_old_check_ends_late()
    {
        _desk.CanLeaveOut = true;
        var hold = new TaskCompletionSource();
        _desk.Hold = hold.Task;
        var late = _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct);
        var next = new Desk { CanLeaveOut = false };
        _screen.Window = next;
        hold.SetResult();
        await late;
        next.Hidden = 0;

        await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct);

        next.Hidden.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Clicks_go_through_the_window_and_the_tester_can_press_it_again_after()
    {
        await _screen.ClickAsync(5, 5, ct: Ct);

        _desk.ClicksThrough.ShouldBe([true]);
        _desk.LetsThrough.ShouldBeFalse();
    }

    [Fact]
    public async Task A_click_that_fails_leaves_the_window_usable()
    {
        _desk.ClickFails = true;

        await Should.ThrowAsync<InvalidOperationException>(() => _screen.ClickAsync(5, 5, ct: Ct));

        _desk.LetsThrough.ShouldBeFalse();
    }

    [Fact]
    public async Task Beside_the_app_nothing_is_checked_or_hidden()
    {
        _screen.Window = null;

        await _screen.ScreenshotAreaAsync(0, 0, 200, 200, Ct);
        await _screen.ClickAsync(5, 5, ct: Ct);

        (_desk.Pictures, _desk.Hidden).ShouldBe((1, 0));
        _desk.ClicksThrough.ShouldBe([false]);
    }

    [Fact]
    public void The_adapters_get_it_in_place_of_the_real_screen()
    {
        var services = new ServiceCollection().AddSingleton<IScreen>(_ => _desk).AddSingleton<IFrontWindow, Front>();

        FloatingScreen.AddTo(services);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IScreen>().ShouldBeSameAs(provider.GetRequiredService<FloatingScreen>());
        provider.GetRequiredService<IFrontWindow>().ShouldBeOfType<FloatingFront>();
    }

    [Fact]
    public void While_the_window_floats_no_other_window_gets_the_front_back()
    {
        var front = new FloatingFront(new Front(), _screen);
        front.Current().ShouldBeNull();

        _screen.Window = null;

        front.Current().ShouldBe(new FrontWindow(7));
    }

    private sealed class Front : IFrontWindow
    {
        public FrontWindow? Current() => new(7);

        public Task<bool> BringBackAsync(FrontWindow window, CancellationToken ct) => Task.FromResult(true);
    }

    private static bool HasWindow(ScreenFrame picture) => ColorAt(picture, 100, 100) != SKColors.White;

    private static SKColor ColorAt(ScreenFrame picture, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(picture.Png);
        return bitmap.GetPixel(x, y);
    }

    /// <summary>A white app with VERA's dark window, with an orange label, over a part of it.</summary>
    private sealed class Desk : IScreen, IFloatingWindow
    {
        private bool _leftOut;

        public bool CanLeaveOut { get; set; }

        public bool WrongWhenLeftOut { get; set; }

        public bool FailsWhenLeftOut { get; set; }

        public bool ClickFails { get; set; }

        public bool IsShown { get; private set; } = true;

        public bool LetsThrough { get; private set; }

        public int Hidden { get; set; }

        public int Pictures { get; private set; }

        public List<bool> ClicksThrough { get; } = [];

        public ScreenRect Place => new(50, 50, 120, 120);

        public ScreenRect Mark => new(60, 60, 40, 20);

        /// <summary>What leaving the window out waits for.</summary>
        public Task Hold { get; set; } = Task.CompletedTask;

        public Task LeaveOutAsync(bool yes)
        {
            _leftOut = yes;
            return Hold;
        }

        public Task ShowAsync(bool yes)
        {
            (IsShown, Hidden) = (yes, Hidden + (yes ? 0 : 1));
            return Task.CompletedTask;
        }

        public Task LetClicksThroughAsync(bool yes)
        {
            LetsThrough = yes;
            return Task.CompletedTask;
        }

        public Task<ScreenFrame> ScreenshotAreaAsync(int left, int top, int width, int height, CancellationToken ct = default)
        {
            if (_leftOut && FailsWhenLeftOut)
            {
                throw new InvalidOperationException("no picture");
            }

            Pictures++;
            using var bitmap = new SKBitmap(width, height);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(_leftOut && WrongWhenLeftOut ? SKColors.Navy : SKColors.White);
            if (IsShown && !(_leftOut && CanLeaveOut))
            {
                using var dark = new SKPaint { Color = SKColors.Black };
                using var orange = new SKPaint { Color = SKColors.Orange };
                canvas.DrawRect(Place.X - left, Place.Y - top, Place.Width, Place.Height, dark);
                canvas.DrawRect(Mark.X - left, Mark.Y - top, Mark.Width, Mark.Height, orange);
            }

            canvas.Flush();
            using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new ScreenFrame(width, height, 1, width, height, png.ToArray(), DateTimeOffset.UtcNow, Pictures));
        }

        public Task ClickAsync(int x, int y, MouseButton button = MouseButton.Left, int clicks = 1, CancellationToken ct = default)
        {
            ClicksThrough.Add(LetsThrough);
            return ClickFails ? throw new InvalidOperationException("no click") : Task.CompletedTask;
        }

        public Task<ScreenFrame> ScreenshotAsync(double? scale = null, CancellationToken ct = default) => ScreenshotAreaAsync(0, 0, 200, 200, ct);

        public Task MoveAsync(int x, int y, CancellationToken ct = default) => Task.CompletedTask;

        public Task ScrollAsync(int x, int y, int deltaY, int deltaX = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task DragAsync(int fromX, int fromY, int toX, int toY, MouseButton button = MouseButton.Left, CancellationToken ct = default) => Task.CompletedTask;

        public Task TypeTextAsync(string text, TypeTextOptions? options = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task KeyAsync(string combo, int repeat = 1, CancellationToken ct = default) => Task.CompletedTask;
    }
}
