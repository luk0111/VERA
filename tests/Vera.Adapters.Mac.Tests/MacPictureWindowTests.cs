using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Input;

namespace Vera.Adapters.Mac.Tests;

/// <summary>Recording in Pure CV on a Mac: the mouse and the window are in points, the picture has two pixels per point (Retina).</summary>
public sealed class MacPictureWindowTests
{
    private const int App = 7;
    private const int OtherApp = 8;

    private static readonly ScreenRect Window = new(100, 200, 400, 300);

    [Fact]
    public async Task Text_is_placed_where_the_mouse_would_be()
    {
        var app = new FakeMac(new ScreenText("Log in", new ScreenRect(20, 40, 120, 30), 1, [new TextPiece(0, 3, new ScreenRect(20, 40, 60, 30))]));

        var line = (await app.Picture().ReadAsync(() => { })).ShouldNotBeNull().Single();

        line.Text.ShouldBe("Log in");
        line.Bounds.ShouldBe(new ScreenRect(110, 220, 60, 15));
        line.Words!.Single().Bounds.ShouldBe(new ScreenRect(110, 220, 30, 15));
        app.Asked.ShouldBe(Window);
    }

    [Fact]
    public async Task The_picture_is_told_as_taken_before_its_text_is_read()
    {
        var app = new FakeMac();

        await app.Picture().ReadAsync(() => app.Steps.Add("taken"));

        app.Steps.ShouldBe(["picture", "taken", "text"]);
    }

    [Fact]
    public async Task Nothing_is_read_while_the_app_is_not_in_front()
    {
        // The picture is of the screen: it would show the other app's text.
        var app = new FakeMac { InFront = false };

        (await app.Picture().ReadAsync(() => { })).ShouldBeNull();
        app.Asked.ShouldBeNull();
    }

    [Fact]
    public async Task Nothing_is_read_from_a_minimized_or_closed_window()
    {
        (await new FakeMac { Minimized = true }.Picture().ReadAsync(() => { })).ShouldBeNull();
        (await new FakeMac { Gone = true }.Picture().ReadAsync(() => { })).ShouldBeNull();
        new FakeMac { Gone = true }.Picture().IsAt(110, 210).ShouldBeFalse();
    }

    [Theory]
    [InlineData(100, 200, App, true)]
    [InlineData(499, 499, App, true)]
    [InlineData(500, 300, App, false)]
    [InlineData(300, 5, App, false)]
    [InlineData(300, 300, OtherApp, false)]
    public void The_mouse_is_on_the_app_only_inside_its_window(int x, int y, int process, bool isAt) =>
        new FakeMac { ProcessUnder = process }.Picture().IsAt(x, y).ShouldBe(isAt);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_macOS_does_not_say_whose_it_is_the_app_in_front_counts(bool inFront) =>
        new FakeMac { ProcessUnder = null, InFront = inFront }.Picture().IsAt(300, 300).ShouldBe(inFront);

    [Fact]
    public void Only_the_apps_own_menu_bar_or_other_windows_are_told_as_unseen()
    {
        new FakeMac().Picture().WhyUnseen(300, 5).ShouldBe(MacPictureWindow.OutsideWindow);
        new FakeMac().Picture().WhyUnseen(300, 300).ShouldBeNull();
        new FakeMac { ProcessUnder = OtherApp }.Picture().WhyUnseen(300, 5).ShouldBeNull();
        new FakeMac { ProcessUnder = null }.Picture().WhyUnseen(300, 5).ShouldBeNull();
    }

    private sealed class FakeMac(params ScreenText[] lines) : IWindowGeometry, IScreen, ITextReader
    {
        public bool InFront { get; init; } = true;

        public bool Minimized { get; init; }

        public bool Gone { get; init; }

        public int? ProcessUnder { get; init; } = App;

        public ScreenRect? Asked { get; private set; }

        public List<string> Steps { get; } = [];

        public MacPictureWindow Picture() => new(App, 1, this, this, this, (_, _) => ProcessUnder, () => InFront);

        public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
        {
            Steps.Add("text");
            return Task.FromResult<IReadOnlyList<ScreenText>>(lines);
        }

        public Task<ScreenFrame> ScreenshotAreaAsync(int left, int top, int width, int height, CancellationToken ct = default)
        {
            Steps.Add("picture");
            Asked = new ScreenRect(left, top, width, height);
            return Task.FromResult(new ScreenFrame(width * 2, height * 2, 2, width * 2, height * 2, [], DateTimeOffset.UnixEpoch, 1));
        }

        public nint Find(AppTarget target) => 1;

        public ScreenRect? VisibleBounds(nint window) => Gone ? throw new InvalidOperationException("gone") : Window;

        public bool IsMinimized(nint window) => Minimized;

        public Task<bool> BringToFrontAsync(nint window, CancellationToken ct) => throw new NotSupportedException();

        public string Title(nint window) => "";

        public void Release(nint window)
        {
        }

        public Task<ScreenFrame> ScreenshotAsync(double? scale = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ClickAsync(int x, int y, MouseButton button = MouseButton.Left, int clicks = 1, CancellationToken ct = default) => throw new NotSupportedException();

        public Task MoveAsync(int x, int y, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ScrollAsync(int x, int y, int deltaY, int deltaX = 0, CancellationToken ct = default) => throw new NotSupportedException();

        public Task DragAsync(int fromX, int fromY, int toX, int toY, MouseButton button = MouseButton.Left, CancellationToken ct = default) => throw new NotSupportedException();

        public Task TypeTextAsync(string text, TypeTextOptions? options = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task KeyAsync(string combo, int repeat = 1, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
