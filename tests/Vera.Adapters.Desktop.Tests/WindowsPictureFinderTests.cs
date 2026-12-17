using SkiaSharp;

namespace Vera.Adapters.Desktop.Tests;

public sealed class WindowsPictureFinderTests
{
    [Fact]
    public async Task A_flat_picture_has_no_face()
    {
        using var bitmap = new SKBitmap(400, 300);
        bitmap.Erase(SKColors.LightGray);
        using var image = SKImage.FromBitmap(bitmap);

        (await new WindowsPictureFinder().FindAsync(image.Encode(SKEncodedImageFormat.Png, 100).ToArray(), TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }
}
