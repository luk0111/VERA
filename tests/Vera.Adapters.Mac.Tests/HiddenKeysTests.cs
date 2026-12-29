using Vera.Adapters.Desktop;

namespace Vera.Adapters.Mac.Tests;

/// <summary>macOS hides the keys while a password field has the keyboard, also from one such field to the next.</summary>
public sealed class HiddenKeysTests
{
    private readonly HiddenKeys _keys = new(wait: 500);

    [Fact]
    public void Told_once_each_time_the_keys_become_hidden()
    {
        Look(hidden: true, 1000).ShouldBe(new HiddenKeysInput(1000));
        Look(hidden: true, 1200).ShouldBeNull();
        Look(hidden: false, 1400).ShouldBeNull();
        Look(hidden: true, 1600).ShouldBe(new HiddenKeysInput(1600));
    }

    [Fact]
    public void Told_again_when_still_hidden_a_while_after_a_click()
    {
        Look(hidden: true, 1000);
        _keys.Clicked(4000);

        Look(hidden: true, 4500).ShouldBeNull();
        Look(hidden: true, 4501).ShouldBe(new HiddenKeysInput(4501, Again: true));
        Look(hidden: true, 5200).ShouldBeNull();
    }

    [Fact]
    public void A_click_that_leaves_the_password_field_tells_nothing()
    {
        Look(hidden: true, 1000);
        _keys.Clicked(4000);

        Look(hidden: false, 4200).ShouldBeNull();
        Look(hidden: false, 4600).ShouldBeNull();
        Look(hidden: true, 9000).ShouldBe(new HiddenKeysInput(9000));
        Look(hidden: true, 9600).ShouldBeNull();
    }

    [Fact]
    public void The_click_that_went_into_the_first_field_is_told_once()
    {
        _keys.Clicked(900);

        Look(hidden: true, 1000).ShouldBe(new HiddenKeysInput(1000));
        Look(hidden: true, 1600).ShouldBeNull();
    }

    [Fact]
    public void Another_app_in_front_is_not_told()
    {
        _keys.Look(hidden: true, () => false, 1000).ShouldBeNull();
        Look(hidden: true, 1200).ShouldBe(new HiddenKeysInput(1200));

        _keys.Clicked(2000);
        _keys.Look(hidden: true, () => false, 2600).ShouldBeNull();
    }

    private HiddenKeysInput? Look(bool hidden, long now) => _keys.Look(hidden, () => true, now);
}
