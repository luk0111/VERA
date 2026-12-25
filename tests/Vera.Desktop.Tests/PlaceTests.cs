using Avalonia;

using Vera.Desktop.Services;
using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

public sealed class PlaceTests
{
    private static readonly PixelRect Screen = new(0, 30, 1600, 900);
    private static readonly PixelRect Second = new(1600, 0, 1200, 800);

    [Fact]
    public void Room_on_the_right_is_used_first() =>
        BesideApp.Find(new PixelRect(400, 100, 700, 700), [Screen], 380, 500).ShouldBe(new PixelRect(1112, 100, 380, 500));

    [Fact]
    public void Then_room_on_the_left() =>
        BesideApp.Find(new PixelRect(600, 100, 900, 700), [Screen], 380, 500).ShouldBe(new PixelRect(208, 100, 380, 500));

    [Fact]
    public void An_app_that_fills_the_screen_sends_VERA_to_another_one() =>
        BesideApp.Find(Screen, [Screen, Second], 380, 500).ShouldBe(new PixelRect(2408, 12, 380, 500));

    [Fact]
    public void Without_room_there_is_no_place() => BesideApp.Find(Screen, [Screen], 380, 500).ShouldBeNull();

    [Fact]
    public void Over_an_app_VERA_sits_in_the_bottom_right_corner_on_the_screen()
    {
        BesideApp.Over(Screen, [Screen], 380, 240).ShouldBe(new PixelRect(1208, 678, 380, 240));
        BesideApp.Over(new PixelRect(0, 0, 1600, 960), [Screen], 380, 2000).ShouldBe(new PixelRect(1208, 42, 380, 876));
    }

    [Theory]
    [InlineData(1190, 100, 1500)]
    [InlineData(900, 880, 400)]
    public void VERA_never_leaves_the_screen_or_covers_the_app(int width, int top, int height)
    {
        var app = new PixelRect(0, top, width, 300);

        var place = BesideApp.Find(app, [Screen], 380, height);

        place.ShouldNotBeNull();
        Screen.Contains(place.Value.TopLeft).ShouldBeTrue();
        place.Value.Bottom.ShouldBeLessThanOrEqualTo(Screen.Bottom);
        place.Value.Intersects(app).ShouldBeFalse();
    }

    [Fact]
    public void Started_from_a_terminal_VERA_works_in_that_folder()
    {
        var app = Path.Combine(Path.GetTempPath(), "VERA-app");
        var root = Path.GetPathRoot(app)!;

        WorkFolder.Choose(Path.GetTempPath(), app, "own").ShouldBe(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())));
        WorkFolder.Choose(root, app, "own").ShouldBe("own");
        WorkFolder.Choose(app, app + Path.DirectorySeparatorChar, "own").ShouldBe("own");
    }
}
