namespace Vera.Core;

/// <summary>
/// Checks a model's verdict against the screen, so a pass or fail is never only the model's word.
/// Text counts when it is in what was read off the screen (<see cref="ScreenState.Texts"/>), in an element's name or value, or, for the title, in the window title; case is ignored.
/// </summary>
public static class EvidenceEvaluator
{
    /// <returns>The judgement as it was, or Inconclusive with the reason when a pass or fail isn't backed by what is on the screen.</returns>
    public static Judgement Check(Judgement judgement, ScreenState screen)
    {
        ArgumentNullException.ThrowIfNull(judgement);
        ArgumentNullException.ThrowIfNull(screen);
        if (judgement.Verdict is not (Verdict.Passed or Verdict.Failed))
        {
            return judgement;
        }

        if (judgement.Evidence.Count == 0)
        {
            return Unbacked(judgement, "it gave no evidence");
        }

        // Every text contains "", so empty evidence would back anything.
        if (judgement.Evidence.Any(e => string.IsNullOrWhiteSpace(e.Text)))
        {
            return Unbacked(judgement, "a piece of its evidence is empty");
        }

        var wrong = judgement.Evidence.FirstOrDefault(e => !Holds(e, screen));
        return wrong is null ? judgement : Unbacked(judgement, wrong.Kind switch
        {
            EvidenceKind.TextShown => $"\"{wrong.Text}\" isn't on the screen",
            EvidenceKind.TextNotShown => $"\"{wrong.Text}\" is on the screen",
            _ => $"the title doesn't contain \"{wrong.Text}\"",
        });
    }

    private static bool Holds(Evidence evidence, ScreenState screen) => evidence.Kind switch
    {
        EvidenceKind.TextShown => Shown(evidence.Text, screen),
        EvidenceKind.TextNotShown => !Shown(evidence.Text, screen),
        _ => Has(screen.WindowTitle, evidence.Text),
    };

    private static bool Shown(string text, ScreenState screen) =>
        screen.Texts.Any(t => Has(t.Text, text))
        || screen.Elements.Any(e => e.Id > 0 && (Has(e.Name, text) || Has(e.Value, text)));

    private static bool Has(string? where, string text) =>
        where is not null && where.Contains(text, StringComparison.OrdinalIgnoreCase);

    private static Judgement Unbacked(Judgement judgement, string why) =>
        judgement with { Verdict = Verdict.Inconclusive, Reason = $"The model said {judgement.Verdict}, but {why}. {judgement.Reason}".TrimEnd() };
}
