using Avalonia;

using Vera.Desktop.Views;

namespace Vera.Desktop.Tests;

public sealed class BesideIconTests
{
    private static readonly PixelRect Screen = new(0, 0, 1600, 900);
    private static readonly PixelRect Second = new(1600, 0, 1200, 800);

    [Fact]
    public void It_starts_at_the_right_edge() => BesideIcon.Start(Screen, 48).ShouldBe(new PixelPoint(1540, 360));

    [Fact]
    public void A_place_on_a_screen_is_kept() => BesideIcon.Keep(new(1700, 50), [Screen, Second], 48).ShouldBe(new PixelPoint(1700, 50));

    [Fact]
    public void Without_that_screen_it_comes_back() => BesideIcon.Keep(new(1700, 50), [Screen], 48).ShouldBe(new PixelPoint(1552, 50));

    [Fact]
    public void VERA_opens_left_of_an_icon_at_the_right_edge() =>
        BesideIcon.Panel(new(1540, 360, 48, 48), [Screen], 420, 640).ShouldBe(new PixelRect(1108, 248, 420, 640));

    [Fact]
    public void And_right_of_one_at_the_left_edge() =>
        BesideIcon.Panel(new(12, 12, 48, 48), [Screen], 420, 640).ShouldBe(new PixelRect(72, 12, 420, 640));

    [Fact]
    public void On_a_small_screen_it_is_shorter() =>
        BesideIcon.Panel(new(740, 100, 48, 48), [new(0, 0, 800, 500)], 420, 640).ShouldBe(new PixelRect(308, 12, 420, 476));

    [Fact]
    public void An_icon_on_the_second_screen_opens_VERA_there() =>
        BesideIcon.Panel(new(1612, 12, 48, 48), [Screen, Second], 420, 640).ShouldBe(new PixelRect(1672, 12, 420, 640));

    [Fact]
    public void Without_room_on_either_side_VERA_stays_on_the_screen() =>
        BesideIcon.Panel(new(276, 100, 48, 48), [new(0, 0, 600, 900)], 420, 640).ShouldBe(new PixelRect(12, 100, 420, 640));
}
