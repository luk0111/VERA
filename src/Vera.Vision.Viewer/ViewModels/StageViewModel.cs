using System.Globalization;

namespace Vera.Vision.Viewer.ViewModels;

/// <summary>The image after one step of a frame.</summary>
/// <param name="Description">e.g. <c>Resize MaxWidth=1280</c>.</param>
/// <param name="ImagePath">Full path of the stage's PNG.</param>
public sealed record StageViewModel(string Name, string Description, string ImagePath)
{
    internal static string Describe(string name, IReadOnlyDictionary<string, string> parameters) =>
        parameters.Count == 0
            ? name
            : string.Create(CultureInfo.InvariantCulture, $"{name} {string.Join(' ', parameters.Select(p => $"{p.Key}={p.Value}"))}");
}
