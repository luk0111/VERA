namespace Vera.Vision.Viewer.ViewModels;

/// <summary>One box on the sent image, in its pixels.</summary>
/// <param name="Label">e.g. <c>3 Button "Save"</c>.</param>
/// <param name="IsChosen">The element the model answered with.</param>
public sealed record BoundaryViewModel(int Id, string Label, double X, double Y, double Width, double Height, bool IsChosen);
