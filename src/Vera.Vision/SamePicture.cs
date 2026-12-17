using Vera.Core;

namespace Vera.Vision;

/// <summary>
/// Reads the text of each picture once: a step covers the same picture up to three times (to find the elements, to pick one, for the saved screenshot).
/// The latest few readings are kept, only in memory.
/// </summary>
public sealed class SamePictureTextReader(ITextReader inner) : ITextReader
{
    private readonly LatestPictures<IReadOnlyList<ScreenText>> _read = new();

    public ITextReader Inner => inner;

    /// <inheritdoc />
    public Task<IReadOnlyList<ScreenText>> ReadAsync(ReadOnlyMemory<byte> png, CancellationToken ct) => _read.GetAsync(png, inner.ReadAsync, ct);
}

/// <summary>Looks for faces, documents and codes on each picture once, as <see cref="SamePictureTextReader"/> does for text.</summary>
public sealed class SamePictureFinder(IPictureFinder inner) : IPictureFinder
{
    private readonly LatestPictures<IReadOnlyList<FoundPicture>> _found = new();

    public IPictureFinder Inner => inner;

    /// <inheritdoc />
    public Task<IReadOnlyList<FoundPicture>> FindAsync(ReadOnlyMemory<byte> png, CancellationToken ct) => _found.GetAsync(png, inner.FindAsync, ct);
}

/// <summary>What was found on the latest pictures. Pictures are compared byte by byte. A failure is not kept. Safe to use from several threads.</summary>
internal sealed class LatestPictures<T>
{
    // The picture and its covered copy, for two screens.
    private const int Kept = 4;

    private readonly Lock _lock = new();
    private readonly LinkedList<(ReadOnlyMemory<byte> Png, T Found)> _latest = [];

    public async Task<T> GetAsync(ReadOnlyMemory<byte> png, Func<ReadOnlyMemory<byte>, CancellationToken, Task<T>> find, CancellationToken ct)
    {
        lock (_lock)
        {
            for (var node = _latest.First; node is not null; node = node.Next)
            {
                if (node.Value.Png.Span.SequenceEqual(png.Span))
                {
                    return node.Value.Found;
                }
            }
        }

        var found = await find(png, ct).ConfigureAwait(false);
        lock (_lock)
        {
            _latest.AddFirst((png, found));
            if (_latest.Count > Kept)
            {
                _latest.RemoveLast();
            }
        }

        return found;
    }
}
