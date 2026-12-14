using System.Globalization;

using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;

namespace Vera.Vision.Viewer.Converters;

/// <summary>Loads a PNG from a path. Null when the file is gone (a pruned frame) or unreadable, so the view shows nothing instead of failing.</summary>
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
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            return new Bitmap(stream);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
