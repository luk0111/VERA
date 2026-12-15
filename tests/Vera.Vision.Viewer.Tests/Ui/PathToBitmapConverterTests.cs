using System.Globalization;

using Avalonia.Media.Imaging;

using SkiaSharp;

using Vera.Vision.Viewer.Converters;

namespace Vera.Vision.Viewer.Tests.Ui;

[Collection(Ui.Collection)]
public sealed class PathToBitmapConverterTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "vera-bitmap-" + Guid.NewGuid().ToString("N") + ".png");

    public PathToBitmapConverterTests()
    {
        using var bitmap = new SKBitmap(1280, 720);
        bitmap.Erase(SKColors.SteelBlue);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(_file, data.ToArray());
    }

    public void Dispose() => File.Delete(_file);

    [Fact]
    public void Width_parameter_decodes_smaller() => Ui.Run(() =>
    {
        var bitmap = Convert(_file, "320").ShouldBeOfType<Bitmap>();

        bitmap.PixelSize.Width.ShouldBe(320);
        bitmap.PixelSize.Height.ShouldBe(180);
    });

    [Fact]
    public void Without_parameter_keeps_full_size() => Ui.Run(() =>
        Convert(_file, null).ShouldBeOfType<Bitmap>().PixelSize.Width.ShouldBe(1280));

    [Fact]
    public void A_width_larger_than_the_image_keeps_full_size() => Ui.Run(() =>
        Convert(_file, "4000").ShouldBeOfType<Bitmap>().PixelSize.Width.ShouldBe(1280));

    [Fact]
    public void Missing_file_is_null() => Ui.Run(() => Convert(_file + ".gone", "320").ShouldBeNull());

    private static object? Convert(string path, string? width) =>
        new PathToBitmapConverter().Convert(path, typeof(Bitmap), width, CultureInfo.InvariantCulture);
}
