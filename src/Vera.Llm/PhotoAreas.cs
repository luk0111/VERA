using System.Runtime.InteropServices;

using SkiaSharp;

using Vera.Core;

namespace Vera.Llm;

/// <summary>
/// Finds the areas of a screenshot that look like a photo (#31). An app's own buttons and backgrounds have few, flat colours; a photo has many,
/// or they change a little from pixel to pixel. It knows nothing about what is on the photo, so it also finds maps, charts and colourful pictures.
/// </summary>
internal static class PhotoAreas
{
    /// <summary>Pixels: a smaller area is an icon.</summary>
    public const int MinSize = 48;

    // The picture is looked at in squares this big.
    private const int Tile = 16;

    // With 16 steps per colour channel: smoothed black letters on white have only greys, at most 16 of them.
    private const int ManyColours = 24;

    // Out of 255, all three channels together: more than nothing, less than an edge.
    private const int SmallStep = 48;

    /// <param name="textLines">Where text is: smoothed letters have many colours too, so they don't count.</param>
    /// <returns>In the picture's pixels.</returns>
    public static IReadOnlyList<ScreenRect> Find(ReadOnlyMemory<byte> png, IReadOnlyList<ScreenRect> textLines)
    {
        using var decoded = SKBitmap.Decode(png.ToArray()) ?? throw new ArgumentException("The screenshot is not an image.", nameof(png));
        using var bitmap = decoded.ColorType == SKColorType.Bgra8888 ? null : decoded.Copy(SKColorType.Bgra8888);
        var picture = bitmap ?? decoded;
        var (width, height) = (picture.Width, picture.Height);

        // One number per pixel, without spare bytes at the ends of rows: for 32-bit pixels there are none.
        var pixels = MemoryMarshal.Cast<byte, uint>(picture.GetPixelSpan());
        var isText = TextMask(textLines, width, height);

        var (columns, rows) = ((width + Tile - 1) / Tile, (height + Tile - 1) / Tile);
        var photo = new Likeness[columns, rows];
        var seen = new int[1 << 12];
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                photo[column, row] = LikenessOf(pixels, isText, width, height, column, row, seen, (row * columns) + column + 1);
            }
        }

        var found = new List<ScreenRect>();
        foreach (var area in Joined(photo, width, height))
        {
            var exact = WithoutFlatEdges(pixels, width, area);
            if (exact.Width >= MinSize && exact.Height >= MinSize)
            {
                found.Add(exact);
            }
        }

        return found;
    }

    private enum Likeness
    {
        None,

        /// <summary>Partly: it belongs to the photo it touches, and is none by itself.</summary>
        Edge,

        Photo,
    }

    private static bool[] TextMask(IReadOnlyList<ScreenRect> lines, int width, int height)
    {
        // Text recognition's boxes hug the letters.
        const int around = 2;
        var mask = new bool[width * height];
        foreach (var line in lines)
        {
            var (left, right) = (Math.Max(0, line.X - around), Math.Min(width, line.X + line.Width + around));
            for (var y = Math.Max(0, line.Y - around); y < Math.Min(height, line.Y + line.Height + around) && left < right; y++)
            {
                mask.AsSpan((y * width) + left, right - left).Fill(true);
            }
        }

        return mask;
    }

    private static Likeness LikenessOf(ReadOnlySpan<uint> pixels, bool[] isText, int width, int height, int column, int row, int[] seen, int mark)
    {
        var (colours, steps, counted) = (0, 0, 0);
        var (right, bottom) = (Math.Min(width, (column + 1) * Tile), Math.Min(height, (row + 1) * Tile));
        for (var y = row * Tile; y < bottom; y++)
        {
            for (var x = column * Tile; x < right; x++)
            {
                var at = (y * width) + x;
                if (isText[at])
                {
                    continue;
                }

                counted++;
                var pixel = pixels[at];

                // The same list for every tile: a colour counts once when it carries this tile's mark.
                ref var last = ref seen[((pixel >> 4) & 0xF) | ((pixel >> 8) & 0xF0) | ((pixel >> 12) & 0xF00)];
                if (last != mark)
                {
                    last = mark;
                    colours++;
                }

                if ((x + 1 < width && IsSmallStep(pixel, pixels[at + 1])) || (y + 1 < height && IsSmallStep(pixel, pixels[at + width])))
                {
                    steps++;
                }
            }
        }

        return colours >= ManyColours || (steps * 2 > counted && counted * 2 > Tile * Tile) ? Likeness.Photo
            : steps * 5 > counted && counted > 0 ? Likeness.Edge
            : Likeness.None;
    }

    private static bool IsSmallStep(uint a, uint b)
    {
        if (a == b)
        {
            return false;
        }

        return Channel(0) + Channel(8) + Channel(16) <= SmallStep;

        int Channel(int shift) => Math.Abs((int)((a >> shift) & 0xFF) - (int)((b >> shift) & 0xFF));
    }

    // Squares that touch side by side are one area: the box around them.
    private static IEnumerable<ScreenRect> Joined(Likeness[,] photo, int width, int height)
    {
        var (columns, rows) = (photo.GetLength(0), photo.GetLength(1));
        var next = new Stack<(int Column, int Row, bool IsEdge)>();
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                if (photo[column, row] != Likeness.Photo)
                {
                    continue;
                }

                var (left, top, right, bottom) = (column, row, column, row);
                next.Push((column, row, false));
                photo[column, row] = Likeness.None;
                while (next.TryPop(out var at))
                {
                    (left, top, right, bottom) = (Math.Min(left, at.Column), Math.Min(top, at.Row), Math.Max(right, at.Column), Math.Max(bottom, at.Row));
                    if (at.IsEdge)
                    {
                        continue;
                    }

                    foreach (var (c, r) in new[] { (at.Column - 1, at.Row), (at.Column + 1, at.Row), (at.Column, at.Row - 1), (at.Column, at.Row + 1) })
                    {
                        if (c >= 0 && c < columns && r >= 0 && r < rows && photo[c, r] != Likeness.None)
                        {
                            next.Push((c, r, photo[c, r] == Likeness.Edge));
                            photo[c, r] = Likeness.None;
                        }
                    }
                }

                var (x, y) = (left * Tile, top * Tile);
                yield return new ScreenRect(x, y, Math.Min(width, (right + 1) * Tile) - x, Math.Min(height, (bottom + 1) * Tile) - y);
            }
        }
    }

    // The squares at the edges also hold what is around the photo: rows and columns of one colour, the same as the outermost one.
    private static ScreenRect WithoutFlatEdges(ReadOnlySpan<uint> pixels, int width, ScreenRect area)
    {
        var (left, top, right, bottom) = (area.X, area.Y, area.X + area.Width - 1, area.Y + area.Height - 1);
        var colour = pixels[(top * width) + left];
        while (top < bottom && IsFlat(pixels, (top * width) + left, 1, right - left + 1, colour))
        {
            top++;
        }

        colour = pixels[(bottom * width) + left];
        while (bottom > top && IsFlat(pixels, (bottom * width) + left, 1, right - left + 1, colour))
        {
            bottom--;
        }

        colour = pixels[(top * width) + left];
        while (left < right && IsFlat(pixels, (top * width) + left, width, bottom - top + 1, colour))
        {
            left++;
        }

        colour = pixels[(top * width) + right];
        while (right > left && IsFlat(pixels, (top * width) + right, width, bottom - top + 1, colour))
        {
            right--;
        }

        return new ScreenRect(left, top, right - left + 1, bottom - top + 1);
    }

    private static bool IsFlat(ReadOnlySpan<uint> pixels, int start, int step, int count, uint colour)
    {
        for (var i = 0; i < count; i++)
        {
            if (pixels[start + (i * step)] != colour)
            {
                return false;
            }
        }

        return true;
    }
}
