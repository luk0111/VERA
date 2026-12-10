using SkiaSharp;

namespace Vera.Vision.Tests;

internal static class Images
{
    public static SKBitmap Filled(int width, int height, SKColor color)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(color);
        return bitmap;
    }

    public static byte[] Png(int width, int height, SKColor? color = null)
    {
        using var bitmap = Filled(width, height, color ?? SKColors.White);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static SKBitmap Decode(byte[] png) => SKBitmap.Decode(png);
}
