using System.Buffers.Binary;
using System.Globalization;

using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Vera.Vision.Viewer.Converters;

/// <summary>
/// Loads a PNG from a path. Null when the file is gone (a pruned frame) or unreadable, so the view shows nothing instead of failing.
/// A width as the parameter (e.g. <c>ConverterParameter=320</c>) decodes a smaller copy for thumbnails; it never enlarges.
/// </summary>
public sealed class PathToBitmapConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || path.Length == 0 || !File.Exists(path))
        {
            return null;
        }

        try
        {
            // Read into memory first, so the file isn't held open and VERA can still prune it.
            var bytes = File.ReadAllBytes(path);
            using var stream = new MemoryStream(bytes);
            return Width(parameter) is { } width && PngWidth(bytes) is { } actual && width < actual
                ? Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.MediumQuality)
                : new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();

    private static int? Width(object? parameter) => parameter switch
    {
        int i when i > 0 => i,
        string s when int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i > 0 => i,
        _ => null,
    };

    // A PNG starts with an 8-byte signature, then the IHDR chunk: length, "IHDR", width (big endian).
    private static int? PngWidth(ReadOnlySpan<byte> png) =>
        png.Length >= 24 && png[..8].SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])
            ? BinaryPrimitives.ReadInt32BigEndian(png[16..20])
            : null;
}
