namespace Vera.Core;

/// <summary>What a piece of evidence says about the screen.</summary>
public enum EvidenceKind
{
    /// <summary>The text is on the screen.</summary>
    TextShown,

    /// <summary>The text is not on the screen.</summary>
    TextNotShown,

    /// <summary>The window's title contains the text.</summary>
    TitleContains,
}

/// <summary>One thing on the screen a verdict rests on, e.g. that "Wrong password" is shown. <see cref="EvidenceEvaluator"/> checks it in code.</summary>
public sealed record Evidence(EvidenceKind Kind, string Text);

/// <summary>The model's verdict on a test, with the evidence it rests on.</summary>
public sealed record Judgement(Verdict Verdict, string Reason, IReadOnlyList<Evidence> Evidence);
