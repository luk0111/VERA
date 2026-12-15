using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

using Vera.Vision.Viewer.Theming;

namespace Vera.Vision.Viewer.Tests.Ui;

[Collection(Ui.Collection)]
public sealed class ThemeTests
{
    private static readonly string[] Keys =
    [
        "CanvasBrush", "HeaderBrush", "CardBrush", "BorderSubtleBrush", "TextBrush", "MutedBrush", "HoverBrush",
        "SelectedBrush", "SelectedHoverBrush", "SelectedTextBrush", "ThumbBackgroundBrush", "SuccessBrush",
        "PrussianBrush", "OrangeBrush", "AlabasterBrush",
    ];

    [Theory]
    [InlineData(ThemePreference.System, "Default")]
    [InlineData(ThemePreference.Light, "Light")]
    [InlineData(ThemePreference.Dark, "Dark")]
    public void From_maps_each_preference(ThemePreference preference, string variant) =>
        ThemeVariants.From(preference).Key.ShouldBe(variant);

    [Fact]
    public void CardBrush_differs_between_light_and_dark() => Ui.Run(() =>
    {
        Color(Find("CardBrush", ThemeVariant.Light)).ShouldNotBe(Color(Find("CardBrush", ThemeVariant.Dark)));
        Color(Find("TextBrush", ThemeVariant.Light)).ShouldNotBe(Color(Find("TextBrush", ThemeVariant.Dark)));
    });

    [Fact]
    public void Every_brush_exists_in_both_themes_and_none_is_pure_black() => Ui.Run(() =>
    {
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            foreach (var key in Keys)
            {
                var colors = Find(key, variant) switch
                {
                    ISolidColorBrush s => [s.Color],
                    IGradientBrush g => g.GradientStops.Select(s => s.Color).ToArray(),
                    var other => throw new ShouldAssertException($"{key} in {variant} is {other?.GetType().Name ?? "missing"}"),
                };
                colors.ShouldAllBe(c => !(c.R == 0 && c.G == 0 && c.B == 0), $"{key} in {variant}");
            }
        }
    });

    [Fact]
    public void Dark_canvas_is_the_github_gradient() => Ui.Run(() =>
    {
        var canvas = Find("CanvasBrush", ThemeVariant.Dark).ShouldBeAssignableTo<IGradientBrush>()!;

        canvas.GradientStops.Select(s => s.Color.ToString()).ShouldBe(["#ff161b22", "#ff0d1117"]);
    });

    private static object? Find(string key, ThemeVariant variant)
    {
        Application.Current!.TryFindResource(key, variant, out var value).ShouldBeTrue($"{key} in {variant}");
        return value;
    }

    private static Color Color(object? brush) => brush.ShouldBeAssignableTo<ISolidColorBrush>()!.Color;
}
