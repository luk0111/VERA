using System.Globalization;

using Vera.Vision.Steps;

namespace Vera.Vision;

/// <summary>Makes steps from the settings. To add a step: write the class, add one line to <see cref="Makers"/>, and a test.</summary>
public static class StepFactory
{
    private static readonly Dictionary<string, Func<StepParameters, IImageStep>> Makers = new(StringComparer.OrdinalIgnoreCase)
    {
        [ResizeStep.StepName] = p => new ResizeStep(p.Int("MaxWidth", ResizeStep.DefaultMaxWidth, min: 1)),
        [GrayscaleStep.StepName] = _ => new GrayscaleStep(),
        [ContrastStep.StepName] = p => new ContrastStep(p.Double("Amount", ContrastStep.DefaultAmount, min: 0)),
        [SharpenStep.StepName] = p => new SharpenStep(p.Double("Amount", SharpenStep.DefaultAmount, min: 0)),
    };

    /// <summary>The step names the settings may use.</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Makers.Keys];

    /// <exception cref="ArgumentException">The name is unknown or a parameter is not a valid number. The message says which.</exception>
    public static IImageStep Create(StepSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (!Makers.TryGetValue(spec.Name ?? "", out var make))
        {
            throw new ArgumentException($"Unknown image step '{spec.Name}'. Steps: {string.Join(", ", Names)}.");
        }

        return make(new StepParameters(spec));
    }

    private sealed class StepParameters(StepSpec spec)
    {
        public int Int(string name, int fallback, int min) =>
            Read(name, fallback, text => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= min ? v : null, $"a whole number of at least {min}");

        public double Double(string name, double fallback, double min) =>
            Read(name, fallback, text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= min && double.IsFinite(v) ? v : null, $"a number of at least {min.ToString(CultureInfo.InvariantCulture)}");

        private T Read<T>(string name, T fallback, Func<string, T?> parse, string expected)
            where T : struct
        {
            var text = spec.Parameters.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
            if (text is null)
            {
                return fallback;
            }

            return parse(text) ?? throw new ArgumentException($"Image step '{spec.Name}': {name} must be {expected}, not '{text}'.");
        }
    }
}
