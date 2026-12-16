using Vera.Core;

namespace Vera.Adapters.Desktop.Tests;

public sealed class Win32WindowGeometryTests
{
    private static readonly ScreenRect Monitor = new(0, 0, 1920, 1080);
    private static readonly ScreenRect WorkArea = new(0, 0, 1920, 1032);

    [Fact]
    public void A_window_reaching_under_the_taskbar_is_cut_at_the_taskbar()
    {
        // The taskbar's buttons would be in the picture, and the model would offer them as the app's elements.
        Win32WindowGeometry.ScreenArea(new ScreenRect(190, 650, 1440, 620), Monitor, WorkArea).ShouldBe(WorkArea);
    }

    [Fact]
    public void A_full_screen_window_keeps_the_whole_monitor()
    {
        Win32WindowGeometry.ScreenArea(Monitor, Monitor, WorkArea).ShouldBe(Monitor);
    }
}
