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

    [Fact]
    public void Vision_mode_gets_the_screen_adapter()
    {
        var screen = Substitute.For<IAppAdapter>();
        var choose = AdapterChooser.Create(() => _native, () => screen);

        choose(new AppTarget("Notes", AppPlatform.Desktop, "", Mode: InteractionMode.Vision)).ShouldBeSameAs(screen);
    }

    [Fact]
    public void Classic_gets_this_systems_adapter()
    {
        var choose = AdapterChooser.Create(() => _native, () => Substitute.For<IAppAdapter>());

        choose(new AppTarget("Notes", AppPlatform.Desktop, "", Mode: InteractionMode.UiTree)).ShouldBeSameAs(_native);
    }

    [Theory]
    [InlineData(AppPlatform.Desktop, InteractionMode.Vision)]
    [InlineData(AppPlatform.Screen, InteractionMode.UiTree)]
    public void Vision_without_a_screen_adapter_says_it_is_not_available(AppPlatform platform, InteractionMode mode)
    {
        var choose = AdapterChooser.Create(() => _native, null);

        Should.Throw<NotSupportedException>(() => choose(new AppTarget("Remote desktop", platform, "", Mode: mode)))
            .Message.ShouldBe("Pure Computer Vision isn't available on this system.");
    }
}
