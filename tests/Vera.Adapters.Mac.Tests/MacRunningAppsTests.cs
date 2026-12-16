using Vera.Adapters.Mac;
using Vera.Core;

namespace Vera.Adapters.Mac.Tests;

public sealed class MacRunningAppsTests
{
    private const int OwnProcess = 1;

    [Fact]
    public void The_place_of_an_app_is_its_front_window_without_small_helpers()
    {
        MacWindowInfo[] windows =
        [
            new(2, "Word", "", 0, Height: 30, Bounds: new ScreenRect(0, 0, 300, 30)),
            new(3, "Safari", "Apple", 0, Height: 700, Bounds: new ScreenRect(5, 5, 900, 700)),
            new(2, "Word", "Document1", 0, Height: 800, Bounds: new ScreenRect(10, 40, 900, 800)),
        ];

        MacRunningApps.PlaceOf(2, windows).ShouldBe(new ScreenRect(10, 40, 900, 800));
        MacRunningApps.PlaceOf(9, windows).ShouldBeNull();
    }

    // An app in full screen while VERA is in front: its window isn't on the screen.
    [Fact]
    public void An_app_on_another_desktop_is_where_its_biggest_window_is() =>
        MacRunningApps.PlaceElsewhere(
            2,
            [
                new(2, "Word", "", 0, Height: 500, Bounds: new ScreenRect(0, 456, 500, 500)),
                new(2, "Word", "Document1", 0, Height: 956, Bounds: new ScreenRect(0, 0, 1470, 956)),
                new(3, "Safari", "Apple", 0, Height: 2000, Bounds: new ScreenRect(0, 0, 3000, 2000)),
            ]).ShouldBe(new ScreenRect(0, 0, 1470, 956));

    [Fact]
    public void One_row_is_kept_per_app_with_its_first_title()
    {
        var apps = MacRunningApps.Pick(
            [new MacWindowInfo(2, "Safari", "", 0), new MacWindowInfo(2, "Safari", "Apple", 0), new MacWindowInfo(2, "Safari", "Other", 0)],
            OwnProcess);

        apps.ShouldBe([new RunningAppInfo(2, "Safari", "Apple")]);
    }

    [Fact]
    public void An_app_stays_listed_without_a_title() =>
        MacRunningApps.Pick([new MacWindowInfo(2, "Safari", "", 0)], OwnProcess).ShouldBe([new RunningAppInfo(2, "Safari", "")]);

    [Fact]
    public void System_layers_and_VERA_itself_are_left_out()
    {
        var apps = MacRunningApps.Pick(
            [new MacWindowInfo(3, "Dock", "", 20), new MacWindowInfo(OwnProcess, "Vera.Cli", "", 0), new MacWindowInfo(4, "", "", 0)],
            OwnProcess);

        apps.ShouldBeEmpty();
    }

    [Fact]
    public void Apps_in_the_background_are_listed_but_not_system_helpers()
    {
        MacWindowInfo[] onScreen = [new(2, "Safari", "Apple", 0, 20, 800)];
        MacWindowInfo[] all =
        [
            new(2, "Safari", "Apple", 0, 20, 800),
            new(5, "Preview", "", 0, 50, 33),
            new(5, "Preview", "report.pdf", 0, 51, 819),
            new(6, "\u200eWhatsApp", "", 0, 60, 500),
            new(7, "AutoFill", "", 0, 70, 251),
            new(8, "Siri", "", 0, 80, 500),
        ];
        var dock = new Dictionary<int, string> { [2] = "Safari", [5] = "Preview", [6] = "WhatsApp", [9] = "Notes" };

        var apps = MacRunningApps.Pick(MacRunningApps.Combine(onScreen, all, dock), OwnProcess, dock);

        apps.ShouldBe(
        [
            new RunningAppInfo(2, "Safari", "Apple"),
            new RunningAppInfo(5, "Preview", "report.pdf"),
            new RunningAppInfo(6, "WhatsApp", ""),
            new RunningAppInfo(9, "Notes", ""),
        ]);
    }

    [Fact]
    public void The_window_shown_for_a_background_app_is_a_real_one()
    {
        var dock = new Dictionary<int, string> { [5] = "Preview" };

        var shown = MacRunningApps.Shown(MacRunningApps.Combine([], [new(5, "Preview", "", 0, 50, 33), new(5, "Preview", "", 0, 51, 819)], dock));

        shown[5].ShouldBe(51);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void The_real_window_list_can_be_read_on_a_Mac()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Needs macOS.");

        Should.NotThrow(() => new MacRunningApps().List());
    }
}
