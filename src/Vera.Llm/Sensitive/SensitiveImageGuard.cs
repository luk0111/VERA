using SkiaSharp;

using Vera.Core;

namespace Vera.Llm.Sensitive;

/// <summary>
/// Reads the screenshot's text on this computer and paints over sensitive values (<see cref="SensitiveTextFinder"/>) before the picture goes to a model
/// that doesn't run here. The cover is a solid box with "[hidden]", not a blur: a blur can sometimes be read back, and the label tells the model something was there.
/// </summary>
/// <param name="reader">This system's text reader; null when it has none.</param>
/// <param name="extraKeywords">The company's own keywords, from <c>Privacy:SensitiveImage:Keywords</c>.</param>
public sealed class SensitiveImageGuard(ITextReader? reader, IReadOnlyCollection<string> extraKeywords) : IImageGuard
{
    internal const string Label = "[hidden]";

    /// <summary>Windows' OCR reads pictures up to this many pixels wide or high (OcrEngine.MaxImageDimension); bigger screenshots are read at a smaller size.</summary>
    internal const int MaxReadSize = 2600;

    /// <summary>The label is drawn only on boxes at least this high; smaller ones are just painted.</summary>
    private const int MinLabelHeight = 10;

    private static readonly SKColor CoverColor = SKColor.Parse("#14213D");
    private static readonly SKColor LabelColor = SKColor.Parse("#E5E5E5");

    /// <exception cref="SensitiveCheckUnavailableException">There is no text reader, or it can't read text.</exception>
    public async Task<ReadOnlyMemory<byte>> GuardAsync(ReadOnlyMemory<byte> png, CancellationToken ct)
    {
        if (reader is null)
        {
            throw new SensitiveCheckUnavailableException("there is no text reader on this system.");
        }

        var (toRead, scale) = SmallEnoughToRead(png);
        IReadOnlyList<ScreenText> lines;
        try
        {
            lines = await reader.ReadAsync(toRead, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException and not SensitiveCheckUnavailableException)
        {
            throw new SensitiveCheckUnavailableException(e.Message, e);
        }

        var areas = SensitiveTextFinder.Find(lines, extraKeywords);
        return areas.Count == 0 ? png : Paint(png, [.. areas.Select(a => Grow(a, scale))]);
    }

    // The picture the reader gets, and how much smaller it is (1 when not).
    private static (ReadOnlyMemory<byte> Png, double Scale) SmallEnoughToRead(ReadOnlyMemory<byte> png)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(png.ToArray()));
        if (codec is null || Math.Max(codec.Info.Width, codec.Info.Height) <= MaxReadSize)
        {
            return (png, 1);
        }

        var scale = (double)MaxReadSize / Math.Max(codec.Info.Width, codec.Info.Height);
        using var full = SKBitmap.Decode(codec);
        var size = new SKImageInfo(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
        using var small = full.Resize(size, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var image = SKImage.FromBitmap(small);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return (encoded.ToArray(), scale);
    }

    // From the smaller picture's pixels back to the screenshot's, rounded outwards so nothing of the value peeks out.
    private static ScreenRect Grow(ScreenRect area, double scale)
    {
        if (scale >= 1)
        {
            return area;
        }

        var left = (int)Math.Floor(area.X / scale);
        var top = (int)Math.Floor(area.Y / scale);
        var right = (int)Math.Ceiling((area.X + area.Width) / scale);
        var bottom = (int)Math.Ceiling((area.Y + area.Height) / scale);
        return new ScreenRect(left, top, right - left, bottom - top);
    }

    private static byte[] Paint(ReadOnlyMemory<byte> png, IReadOnlyList<ScreenRect> areas)
    {
        using var bitmap = SKBitmap.Decode(png.ToArray());
        using (var canvas = new SKCanvas(bitmap))
        using (var fill = new SKPaint { Color = CoverColor, Style = SKPaintStyle.Fill })
        using (var text = new SKPaint { Color = LabelColor, IsAntialias = true })
        {
            foreach (var area in areas)
            {
                canvas.DrawRect(area.X, area.Y, area.Width, area.Height, fill);
                if (area.Height >= MinLabelHeight)
                {
                    // Kept inside its box, so a long label never paints over the app's text next to it.
                    using var font = new SKFont { Size = Math.Min(area.Height * 0.6f, 14f) };
                    canvas.Save();
                    canvas.ClipRect(new SKRect(area.X, area.Y, area.X + area.Width, area.Y + area.Height));
                    canvas.DrawText(Label, area.X + (area.Width / 2f), area.Y + (area.Height / 2f) + (font.Size / 3f), SKTextAlign.Center, font, text);
                    canvas.Restore();
                }
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }
}
