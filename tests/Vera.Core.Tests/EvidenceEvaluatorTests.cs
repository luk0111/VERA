using Vera.Core;

namespace Vera.Core.Tests;

public sealed class EvidenceEvaluatorTests
{
    private static readonly ScreenState Screen = new(
        "Shop - Sign in",
        [
            new UiElement(0, "Window", "Shop - Sign in", new ScreenRect(0, 0, 400, 300), true, "window"),
            new UiElement(1, "Button", "Log in", new ScreenRect(10, 10, 80, 30), true, "login"),
            new UiElement(2, "Edit", "User name", new ScreenRect(10, 50, 80, 30), true, "user", "tester"),
        ],
        ReadOnlyMemory<byte>.Empty,
        [],
        [new ScreenText("Wrong password. Try again.", new ScreenRect(10, 100, 200, 16), 0.95)]);

    [Theory]
    [InlineData(EvidenceKind.TextShown, "wrong password")]
    [InlineData(EvidenceKind.TextShown, "Log in")]
    [InlineData(EvidenceKind.TextShown, "tester")]
    [InlineData(EvidenceKind.TitleContains, "sign in")]
    [InlineData(EvidenceKind.TextNotShown, "Welcome back")]
    public void A_verdict_whose_evidence_is_on_the_screen_stands(EvidenceKind kind, string text)
    {
        var judgement = new Judgement(Verdict.Passed, "The error shows", [new Evidence(kind, text)]);

        EvidenceEvaluator.Check(judgement, Screen).ShouldBe(judgement);
    }

    [Theory]
    [InlineData(Verdict.Passed, EvidenceKind.TextShown, "Welcome back")]
    [InlineData(Verdict.Failed, EvidenceKind.TextNotShown, "Wrong password")]
    [InlineData(Verdict.Passed, EvidenceKind.TitleContains, "Inbox")]
    public void A_verdict_whose_evidence_is_not_on_the_screen_is_inconclusive(Verdict verdict, EvidenceKind kind, string text)
    {
        var checkedJudgement = EvidenceEvaluator.Check(new Judgement(verdict, "The model says so", [new Evidence(kind, text)]), Screen);

        checkedJudgement.Verdict.ShouldBe(Verdict.Inconclusive);
        checkedJudgement.Reason.ShouldContain(text);
    }

    [Fact]
    public void A_pass_or_fail_without_evidence_is_inconclusive()
    {
        EvidenceEvaluator.Check(new Judgement(Verdict.Passed, "Looks fine", []), Screen).Verdict.ShouldBe(Verdict.Inconclusive);
    }

    // Every text contains "", so empty evidence would back any verdict.
    [Theory]
    [InlineData(EvidenceKind.TextShown, "")]
    [InlineData(EvidenceKind.TextShown, "   ")]
    [InlineData(EvidenceKind.TitleContains, "")]
    [InlineData(EvidenceKind.TextNotShown, " ")]
    public void Evidence_without_text_backs_nothing(EvidenceKind kind, string text)
    {
        var checkedJudgement = EvidenceEvaluator.Check(new Judgement(Verdict.Passed, "Looks fine", [new Evidence(kind, text)]), Screen);

        checkedJudgement.Verdict.ShouldBe(Verdict.Inconclusive);
        checkedJudgement.Reason.ShouldStartWith("The model said Passed, but a piece of its evidence is empty.");
    }

    [Fact]
    public void An_inconclusive_verdict_needs_no_evidence()
    {
        var judgement = new Judgement(Verdict.Inconclusive, "The page never loaded", []);

        EvidenceEvaluator.Check(judgement, Screen).ShouldBe(judgement);
    }
}
