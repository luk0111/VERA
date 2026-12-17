using System.Globalization;

using Microsoft.Extensions.Configuration;

using Vera.Vision;
using Vera.Vision.Frames;

namespace Vera.Application;

/// <summary>How Pure Computer Vision reads a window's elements.</summary>
internal enum VisionReading
{
    /// <summary>With the system's text recognition, on this computer; the model is asked only "where is X?".</summary>
    Ocr,

    /// <summary>The model lists every element, as before OCR-first reading.</summary>
    ModelList,
}

/// <summary>
/// Reads the <c>Vision</c> section: the image steps every screenshot goes through before the model sees it, where frames are saved (#104), and how Pure Computer Vision reads and locates.
/// Try other steps in <c>appsettings.Local.json</c>, e.g. <c>{ "Vision": { "Steps": [ { "Name": "Grayscale" }, { "Name": "Resize", "MaxWidth": 1280 } ] } }</c>.
/// </summary>
internal static class VisionSettings
{
    public const string DefaultFolder = "runs/vision";

    public const int DefaultKeep = 100;

    public const int DefaultZoomBelow = Llm.LlmServiceCollectionExtensions.DefaultZoomBelow;

    /// <summary>The steps in <c>Vision:Steps</c>, in order; <see cref="ImagePipeline.Default"/> when the section is missing.</summary>
    /// <exception cref="VeraConfigurationException">A step is unknown, has no name, or has a bad parameter.</exception>
    public static ImagePipeline ReadPipeline(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var steps = config.GetSection("Vision:Steps");
        if (!steps.Exists())
        {
            return ImagePipeline.Default;
        }

        // Children of a JSON array come back keyed "0", "1", ..., "10": sort them as numbers.
        var specs = steps.GetChildren()
            .OrderBy(s => int.TryParse(s.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : int.MaxValue)
            .Select((s, i) => new StepSpec(
                s["Name"] ?? throw new VeraConfigurationException($"Vision: step {i + 1} in Vision:Steps has no Name."),
                s.GetChildren()
                    .Where(p => !string.Equals(p.Key, "Name", StringComparison.OrdinalIgnoreCase) && p.Value is not null)
                    .ToDictionary(p => p.Key, p => p.Value!, StringComparer.OrdinalIgnoreCase)))
            .ToList();
        try
        {
            return ImagePipeline.From(specs);
        }
        catch (ArgumentException e)
        {
            throw new VeraConfigurationException($"Vision: {e.Message}", e);
        }
    }

    /// <summary>The ReuseThreshold of <c>Vision:Detection</c>: how different two screens must be before the model reads the screen again.</summary>
    /// <exception cref="VeraConfigurationException">It is not a number from 0 to 255.</exception>
    public static double ReadReuseThreshold(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var text = config["Vision:Detection:ReuseThreshold"];
        if (text is null)
        {
            return ScreenSimilarity.DefaultThreshold;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 255)
        {
            throw new VeraConfigurationException($"Vision: Detection:ReuseThreshold must be a number from 0 to 255, not '{text}'.");
        }

        return value;
    }

    /// <summary>How Pure Computer Vision reads a window: <c>Vision:Reading</c>, <see cref="VisionReading.Ocr"/> when it is missing.</summary>
    /// <exception cref="VeraConfigurationException">It is neither Ocr nor ModelList.</exception>
    public static VisionReading ReadReading(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var text = config["Vision:Reading"];
        if (text is null)
        {
            return VisionReading.Ocr;
        }

        // Enum.TryParse also takes numbers ("1"): only the names count.
        return Enum.GetNames<VisionReading>().FirstOrDefault(n => string.Equals(n, text.Trim(), StringComparison.OrdinalIgnoreCase)) is { } name
            ? Enum.Parse<VisionReading>(name)
            : throw new VeraConfigurationException($"'Vision:Reading' in appsettings.json must be Ocr or ModelList, not '{text}'.");
    }

    /// <summary>
    /// <c>Vision:Locate:ZoomBelow</c>: a box the model drew whose larger side is under this many pixels of the screenshot gets a close-up. 40 when it is missing; 0 turns the close-up off.
    /// </summary>
    /// <exception cref="VeraConfigurationException">It is not a whole number from 0 to 1000.</exception>
    public static int ReadZoomBelow(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var text = config["Vision:Locate:ZoomBelow"];
        if (text is null)
        {
            return DefaultZoomBelow;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 1000)
        {
            throw new VeraConfigurationException($"'Vision:Locate:ZoomBelow' in appsettings.json must be a whole number from 0 to 1000, not '{text}'.");
        }

        return value;
    }

    /// <summary>The folder and the on/off switch of <c>Vision:Frames</c>, for Vision Lab.</summary>
    public static VisionFrames ReadFramesLocation(IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var folder = config["Vision:Frames:Folder"];
        return new VisionFrames(string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder, !bool.TryParse(config["Vision:Frames:Save"], out var save) || save);
    }

    /// <summary>A sink that saves frames under <c>Vision:Frames:Folder</c>, or one that saves nothing when <c>Vision:Frames:Save</c> is false.</summary>
    /// <exception cref="VeraConfigurationException">Save or Keep is not valid.</exception>
    public static IFrameSink ReadFrames(IConfiguration config, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(config);
        var frames = config.GetSection("Vision:Frames");
        if (!bool.TryParse(frames["Save"] ?? "true", out var save))
        {
            throw new VeraConfigurationException($"Vision: Frames:Save must be true or false, not '{frames["Save"]}'.");
        }

        if (!save)
        {
            return NullFrameSink.Instance;
        }

        var keepText = frames["Keep"] ?? DefaultKeep.ToString(CultureInfo.InvariantCulture);
        if (!int.TryParse(keepText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var keep) || keep < 1)
        {
            throw new VeraConfigurationException($"Vision: Frames:Keep must be a whole number of at least 1, not '{keepText}'.");
        }

        var folder = string.IsNullOrWhiteSpace(frames["Folder"]) ? DefaultFolder : frames["Folder"]!;
        return new FolderFrameSink(folder, keep, time);
    }
}
