using Vera.Core;
using Vera.Input.Testing;

namespace Vera.Adapters.Mac.Tests;

public sealed class MacAdapterTargetTests
{
    private static readonly ScreenRect Window = new(100, 100, 400, 300);

    private static readonly ScreenState Reading = new(
        "Notes",
        [new UiElement(0, "Window", "Notes", Window, true, "window"), new UiElement(1, "Button", "OK", new ScreenRect(120, 120, 40, 20), true, "ok")],
        ReadOnlyMemory<byte>.Empty,
        []);

    /// <summary>A 1×1 PNG: FakeScreen needs one picture, though nothing here takes a screenshot.</summary>
    private static readonly byte[] OnePixelPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // In the window's screenshot, which starts at the window's corner.
    [Fact]
    public void An_element_is_acted_on_at_its_centre() =>
        MacAdapter.PointOf(Reading, Window, ActionTarget.Element(1)).ShouldBe((40, 30));

    [Fact]
    public void A_point_of_the_screenshot_is_refused_until_the_screen_adapter_exists() =>
        Should.Throw<ActionFailedException>(() => MacAdapter.PointOf(Reading, Window, ActionTarget.At(new ScreenPoint(140, 130))));

    [Fact]
    public void An_element_that_is_gone_is_a_failed_step_not_a_closed_app() =>
        Should.Throw<ActionFailedException>(() => MacAdapter.PointOf(Reading, Window, ActionTarget.Element(9))).Message.ShouldBe("Element 9 is not on the latest screen.");

    [Fact]
    public void The_window_is_a_target_only_for_a_scroll()
    {
        Should.Throw<ActionFailedException>(() => MacAdapter.PointOf(Reading, Window, ActionTarget.Element(0)));
        MacAdapter.PointOf(Reading, Window, ActionTarget.Element(0), orWindow: true).ShouldBe((200, 150));
    }

    [Fact]
    public async Task Restarting_the_app_is_not_supported_yet()
    {
        await using var adapter = new MacAdapter(new FakeScreen([OnePixelPng]));

        await Should.ThrowAsync<NotSupportedException>(() => adapter.RestartAsync(Ct));
    }
}
