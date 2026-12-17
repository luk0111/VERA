namespace Vera.Core.Tests;

/// <summary>Text recognition that takes pictures only up to a size (Windows): bigger ones are read smaller, and the places put back (#31).</summary>
public sealed class ReadSizeTests
{
    [Theory]
    [InlineData(1920, 1080, 1)]
    [InlineData(2600, 2600, 1)]
    [InlineData(5200, 1000, 0.5)]
    [InlineData(1000, 5200, 0.5)]
    public void A_picture_is_made_smaller_only_when_it_is_too_big(int width, int height, double scale) =>
        ReadSize.Scale(width, height, 2600).ShouldBe(scale);

    // Rounded outwards, so nothing of a private word peeks out.
    [Fact]
    public void A_place_on_the_smaller_picture_goes_back_to_the_big_one() =>
        ReadSize.Back(10.4, 20.2, 30.3, 5.1, 0.5).ShouldBe(new ScreenRect(20, 40, 62, 11));
}
