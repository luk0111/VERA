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

    // Remote Desktop (#156): sizes seen in the VM on 2026-12-21, in physical pixels.
    private static readonly ScreenRect RdpFrame = new(0, 0, 1298, 767);

    [Fact]
    public void A_normal_remote_desktop_window_gives_its_remote_screen()
    {
        Win32WindowGeometry.RemotePicture(RdpFrame, new ScreenRect(5, 34, 1280, 720), new ScreenRect(5, 34, 1280, 720))
            .ShouldBe(new ScreenRect(5, 34, 1280, 720));
    }

    [Fact]
    public void A_shrunk_window_leaves_out_its_scrollbars()
    {
        Win32WindowGeometry.RemotePicture(new ScreenRect(100, 100, 900, 600), new ScreenRect(109, 138, 1280, 720), new ScreenRect(109, 138, 865, 536))
            .ShouldBe(new ScreenRect(109, 138, 865, 536));
    }

    [Fact]
    public void A_scrolled_picture_gives_the_part_in_view()
    {
        Win32WindowGeometry.RemotePicture(new ScreenRect(100, 100, 900, 600), new ScreenRect(-400, 138, 1280, 720), new ScreenRect(109, 138, 865, 536))
            .ShouldBe(new ScreenRect(109, 138, 771, 536));
    }

    [Fact]
    public void Full_screen_leaves_out_the_black_borders()
    {
        Win32WindowGeometry.RemotePicture(Monitor, new ScreenRect(320, 180, 1280, 720), Monitor)
            .ShouldBe(new ScreenRect(320, 180, 1280, 720));
    }

    [Fact]
    public void Without_a_remote_picture_the_whole_window_is_used()
    {
        // Still connecting, a sign-in prompt, or disconnected: Remote Desktop shows only its own window.
        Win32WindowGeometry.RemotePicture(RdpFrame, null, new ScreenRect(5, 34, 1280, 720)).ShouldBe(RdpFrame);
        Win32WindowGeometry.RemotePicture(RdpFrame, new ScreenRect(5, 34, 1280, 720), null).ShouldBe(RdpFrame);
    }

    [Fact]
    public void A_picture_out_of_view_falls_back_to_the_whole_window()
    {
        Win32WindowGeometry.RemotePicture(RdpFrame, new ScreenRect(2000, 0, 100, 100), new ScreenRect(5, 34, 1280, 720)).ShouldBe(RdpFrame);
    }
}
