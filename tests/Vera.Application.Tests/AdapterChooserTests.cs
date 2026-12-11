using Vera.Core;

namespace Vera.Application.Tests;

public sealed class AdapterChooserTests
{
    private readonly IAppAdapter _native = Substitute.For<IAppAdapter>();

    [Fact]
    public void An_app_seen_through_its_list_of_elements_gets_this_systems_adapter()
    {
        var choose = AdapterChooser.Create(() => _native);

        choose(new AppTarget("Notes", AppPlatform.Desktop, "")).ShouldBeSameAs(_native);
    }

    [Theory]
    [InlineData(AppPlatform.Desktop, InteractionMode.Vision)]
    [InlineData(AppPlatform.Screen, InteractionMode.UiTree)]
    public void An_app_seen_only_as_a_picture_needs_the_screen_adapter(AppPlatform platform, InteractionMode mode)
    {
        var choose = AdapterChooser.Create(() => _native);

        Should.Throw<NotSupportedException>(() => choose(new AppTarget("Remote desktop", platform, "", Mode: mode)))
            .Message.ShouldBe("The screen adapter isn't built yet.");
    }
}
