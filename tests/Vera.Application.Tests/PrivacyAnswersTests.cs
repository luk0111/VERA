using Vera.Core;
using Vera.Llm;

namespace Vera.Application.Tests;

/// <summary>The tester's answer to "cover them?", once per app or site, given to every window of it.</summary>
public sealed class PrivacyAnswersTests
{
    private static readonly HashSet<PrivateKind> Email = [PrivateKind.Email];

    private readonly PrivacyChoice _choice = new();

    private static ChatAppContext Read(string app, string title, params PrivateKind[] found) =>
        new(1, app, title, [], Found: found.ToHashSet());

    [Fact]
    public void A_window_with_private_things_needs_an_answer()
    {
        var answers = new PrivacyAnswers(_choice);

        answers.Apply(Read("Mail", "Inbox", PrivateKind.Email)).ShouldBeTrue();
    }

    [Fact]
    public void A_window_with_nothing_private_needs_none_and_sends_nothing()
    {
        var answers = new PrivacyAnswers(_choice);

        answers.Apply(Read("Mail", "Inbox")).ShouldBeFalse();
        _choice.SendFor("Inbox").ShouldBeEmpty();
    }

    [Fact]
    public void An_answer_holds_for_the_window()
    {
        var answers = new PrivacyAnswers(_choice);
        var inbox = Read("Mail", "Inbox", PrivateKind.Email);

        answers.Answer(inbox, Email);

        _choice.SendFor("Inbox").ShouldBe(Email);
        answers.For(inbox).ShouldBe(Email);
    }

    // Gmail's title changes with the unread count: same site, no second question.
    [Fact]
    public void Another_page_of_the_same_site_is_not_asked_again()
    {
        var answers = new PrivacyAnswers(_choice);
        answers.Answer(Read("Opera", "Inbox (3) - Gmail", PrivateKind.Email), Email);

        answers.Apply(Read("Opera", "Inbox (4) - Gmail", PrivateKind.Email)).ShouldBeFalse();
        _choice.SendFor("Inbox (4) - Gmail").ShouldBe(Email);
    }

    [Fact]
    public void Another_site_is_asked_for()
    {
        var answers = new PrivacyAnswers(_choice);
        answers.Answer(Read("Opera", "Inbox - Gmail", PrivateKind.Email), Email);

        answers.Apply(Read("Opera", "Cart - eMAG.ro", PrivateKind.Email)).ShouldBeTrue();
        _choice.SendFor("Cart - eMAG.ro").ShouldBeEmpty();
    }

    [Fact]
    public void What_was_found_is_said_in_plain_words() =>
        PrivacyAnswers.Describe([PrivateKind.Code, PrivateKind.Iban, PrivateKind.HideWord]).ShouldBe("an account number (IBAN), a code and words from your hide list");
}

/// <summary>Review findings: a changed answer reaches every page of the site; a window that couldn't be read sends nothing.</summary>
public sealed class PrivacyAnswersReviewTests
{
    private readonly PrivacyChoice _choice = new();

    private static ChatAppContext Read(string title, params PrivateKind[] found) => new(1, "Opera", title, [], Found: found.ToHashSet());

    [Fact]
    public void A_new_answer_reaches_every_page_of_the_site_read_before()
    {
        var answers = new PrivacyAnswers(_choice);
        answers.Answer(Read("Inbox - Gmail", PrivateKind.Email), Enum.GetValues<PrivateKind>().ToHashSet());
        answers.Apply(Read("Sent - Gmail", PrivateKind.Email));

        answers.Answer(Read("Sent - Gmail", PrivateKind.Email), new HashSet<PrivateKind>());

        _choice.SendFor("Inbox - Gmail").ShouldBeEmpty();
        _choice.SendFor(null).ShouldBeEmpty();
    }

    [Fact]
    public void A_window_that_could_not_be_read_sends_nothing_after_an_earlier_send()
    {
        var answers = new PrivacyAnswers(_choice);
        answers.Answer(Read("Cart - eMAG.ro", PrivateKind.Email), Enum.GetValues<PrivateKind>().ToHashSet());

        answers.Apply(new ChatAppContext(1, "Opera", "Inbox - bob@corp.com - Gmail", [], Problem: "The window is minimized."));

        _choice.SendFor(null).ShouldBeEmpty();
    }
}
