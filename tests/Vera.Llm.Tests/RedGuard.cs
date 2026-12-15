using SkiaSharp;

using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

/// <summary>A guard that paints the whole picture red, so a test can see the guarded picture is the one sent; or fails, when given an error.</summary>
internal sealed class RedGuard(Exception? error = null) : IImageGuard
{
    public static readonly SKColor Red = new(255, 0, 0);

    public Task<ReadOnlyMemory<byte>> GuardAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        if (error is not null)
        {
            throw error;
        }

        using var bitmap = SKBitmap.Decode(png.ToArray());
        bitmap.Erase(Red);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Task.FromResult<ReadOnlyMemory<byte>>(data.ToArray());
    }
}
