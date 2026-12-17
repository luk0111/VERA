namespace Vera.Llm;

/// <summary>A part of a text: where it starts and how many characters it has.</summary>
public readonly record struct TextSpan(int Start, int Length);
