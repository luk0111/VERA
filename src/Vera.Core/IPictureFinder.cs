namespace Vera.Core;

/// <summary>What an <see cref="IPictureFinder"/> looks for.</summary>
public enum PictureKind
{
    Face,

    /// <summary>An ID card, a paper or another document shown as a picture.</summary>
    Document,

    /// <summary>A QR code or barcode.</summary>
    Code,
}

/// <summary>Something private that is a picture, not text, and where it is.</summary>
/// <param name="Bounds">In the picture's own pixels, as from an <see cref="ITextReader"/>.</param>
public sealed record FoundPicture(PictureKind Kind, ScreenRect Bounds);

/// <summary>
/// Finds faces, documents and codes in a screenshot with the system's own picture recognition: Apple's on macOS, Windows' on Windows (#31).
/// It runs on this computer; nothing is sent anywhere. A system may know only some of the kinds.
/// </summary>
public interface IPictureFinder
{
    Task<IReadOnlyList<FoundPicture>> FindAsync(ReadOnlyMemory<byte> png, CancellationToken ct);
}
