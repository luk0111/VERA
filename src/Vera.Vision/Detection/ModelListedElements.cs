using System.Collections;

namespace Vera.Vision.Detection;

/// <summary>
/// The elements a model listed because the window couldn't be read with OCR. Read with OCR, a window may truly have no text;
/// listed by a model, finding nothing means the reading failed, so an empty list of these is never kept for reuse.
/// </summary>
public sealed class ModelListedElements(IReadOnlyList<DetectedElement> elements) : IReadOnlyList<DetectedElement>
{
    private readonly IReadOnlyList<DetectedElement> _elements = elements ?? throw new ArgumentNullException(nameof(elements));

    public int Count => _elements.Count;

    public DetectedElement this[int index] => _elements[index];

    public IEnumerator<DetectedElement> GetEnumerator() => _elements.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
