namespace Vera.Core;

/// <summary>
/// Reads the text in a screenshot with the system's own text recognition (OCR): Apple's on macOS, Windows.Media.Ocr on Windows.
/// It runs on this computer; nothing is sent anywhere. It finds text that isn't a button or field, such as an error message or a price.
/// </summary>
public interface ITextReader
{
    /// <returns>The lines of text, top to bottom, with boxes in the picture's pixels (from its top-left corner, not the screen's).</returns>
    /// <exception cref="InvalidOperationException">The system can't read text, e.g. no OCR language is installed on Windows.</exception>
    Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct);
}
