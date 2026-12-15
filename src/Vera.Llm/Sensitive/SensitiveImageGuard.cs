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

        IReadOnlyList<ScreenText> lines;
        try
        {
            lines = await reader.ReadAsync(png, ct).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException and not SensitiveCheckUnavailableException)
        {
            throw new SensitiveCheckUnavailableException(e.Message, e);
        }

        var areas = SensitiveTextFinder.Find(lines, extraKeywords);
        return areas.Count == 0 ? png : Paint(png, areas);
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
