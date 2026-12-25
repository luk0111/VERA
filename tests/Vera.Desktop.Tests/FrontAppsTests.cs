using Vera.Core;
using Vera.Desktop.Services;

namespace Vera.Desktop.Tests;

/// <summary>Windows apps have a window handle; Mac apps have none and are matched by their process id.</summary>
public sealed class FrontAppsTests
{
    private static readonly RunningAppInfo One = new(7, "a.exe", "One", 100);
    private static readonly RunningAppInfo Two = new(7, "a.exe", "Two", 200);
    private static readonly RunningAppInfo Mac = new(9, "Notes", "");

    [Fact]
    public void A_window_is_matched_by_its_handle() => FrontApps.Match([One, Two], new(200), null).ShouldBe(Two);

    [Fact]
    public void On_a_Mac_the_process_is_matched() => FrontApps.Match([Mac], new(9), null).ShouldBe(Mac);

    [Fact]
    public void A_process_id_is_never_taken_for_a_handle() => FrontApps.Match([One], new(7), null).ShouldBeNull();

    [Fact]
    public void With_a_dialog_in_front_the_app_before_it_counts() => FrontApps.Match([One, Two], new(999), new(100)).ShouldBe(One);

    [Fact]
    public void A_closed_app_is_no_app() => FrontApps.Match([Two], null, new(100)).ShouldBeNull();

    [Fact]
    public void A_dialog_of_the_app_leaves_the_app_remembered()
    {
        var memory = new FrontMemory(() => [One]);

        memory.Note(new(100));
        memory.Note(new(999));
        memory.Note(new(999));

        FrontApps.Match([One], new(999), memory.App).ShouldBe(One);
    }

    [Fact]
    public void The_same_window_lists_the_apps_once()
    {
        var listed = 0;
        var memory = new FrontMemory(() =>
        {
            listed++;
            return [One];
        });

        memory.Note(new(100));
        memory.Note(new(100));
        memory.Note(null);
        memory.Note(new(100));

        listed.ShouldBe(1);
    }

    [Fact]
    public void The_desktop_does_not_replace_the_app()
    {
        var memory = new FrontMemory(() => [One]);

        memory.Note(new(100));
        memory.Note(new(5));
        memory.Note(null);

        memory.App.ShouldBe(new FrontWindow(100));
    }

    [Fact]
    public void A_second_app_replaces_the_first()
    {
        var memory = new FrontMemory(() => [One, Two]);

        memory.Note(new(100));
        memory.Note(new(200));

        memory.App.ShouldBe(new FrontWindow(200));
    }
}
