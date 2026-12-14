using SkiaSharp;

namespace Vera.Vision;

/// <summary>One image processing step of the chain, e.g. grayscale. Made by <see cref="StepFactory"/> from the settings.</summary>
public interface IImageStep
{
    /// <summary>The name as written in the settings, e.g. <c>Grayscale</c>.</summary>
    string Name { get; }

    /// <summary>The settings it runs with, as text, e.g. <c>MaxWidth = 1280</c>. Shown in frames and the Lab.</summary>
    IReadOnlyDictionary<string, string> Parameters { get; }

    /// <summary>Returns a new image and how it moved the pixels. Never changes <paramref name="image"/>.</summary>
    StepOutput Apply(SKBitmap image);
}

/// <param name="Image">The new image. The caller disposes it.</param>
/// <param name="Transform"><see cref="PixelTransform.Identity"/> unless the step resized or cropped.</param>
public sealed record StepOutput(SKBitmap Image, PixelTransform Transform);

/// <summary>A step as written in the settings: its name and its parameters as text.</summary>
public sealed record StepSpec(string Name, IReadOnlyDictionary<string, string> Parameters);
