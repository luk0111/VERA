namespace Vera.Llm.Sensitive;

/// <summary>
/// The company's choice to cover sensitive text in screenshots before they go to a model that doesn't run on this computer.
/// From <c>Privacy:SensitiveImage</c> in appsettings.json; off when the section is missing.
/// </summary>
public sealed class SensitiveImageOptions
{
    public const string SectionName = "Privacy:SensitiveImage";

    public bool Enabled { get; set; }

    /// <summary>The company's own keywords, on top of the built-in ones (<see cref="SensitiveKeywords"/>).</summary>
    public string[] Keywords { get; set; } = [];
}
