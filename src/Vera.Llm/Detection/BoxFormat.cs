namespace Vera.Llm.Detection;

/// <summary>Which way a model orders the four numbers of a box.</summary>
public enum BoxFormat
{
    /// <summary>Gemini: y1, x1, y2, x2 (key <c>box_2d</c>).</summary>
    YxGemini,

    /// <summary>qwen3-vl: x1, y1, x2, y2 (key <c>bbox_2d</c>).</summary>
    XyQwen,
}
