namespace Vera.Llm.Tests;

/// <summary>Where in a line the private parts are, so a picture covers only them and not the words around them (#31).</summary>
public sealed class PersonalDataSpansTests
{
    [Theory]
    [InlineData("Write to ana@example.com today", "ana@example.com")]
    [InlineData("Your new password is Summer2026!", "Summer2026!")]
    [InlineData("Your verification code is 482913", "482913")]
    [InlineData("Plata in contul RO49 AAAA 1B31 0075 9384 0000 a reusit", "RO49 AAAA 1B31 0075 9384 0000")]
    [InlineData("Call +40 721 234 567 now", "+40 721 234 567")]
    [InlineData("Hello Croitoru, welcome", "Croitoru")]
    [InlineData("Signed in as [email]", "[email]")]
    public void Only_the_private_part_is_marked(string line, string part)
    {
        var spans = PersonalData.Spans(line, ["croitoru"]);

        spans.Select(s => line.Substring(s.Start, s.Length)).ShouldBe([part]);
    }

    [Fact]
    public void Every_private_part_of_a_line_is_marked()
    {
        const string line = "Contul de iban 347828428 fa fii emis cu codul 3723";

        var spans = PersonalData.Spans(line, []);

        spans.Select(s => line.Substring(s.Start, s.Length)).ShouldBe(["347828428", "3723"]);
    }

    [Theory]
    [InlineData("Hi alex, we have received a request to reset your password.")]
    [InlineData("Preluarea 29303DA0069 a fost finalizată")]
    [InlineData("Order total 2026 lei")]
    [InlineData("")]
    public void A_line_without_personal_data_has_none(string line) => PersonalData.Spans(line, []).ShouldBeEmpty();

    // The picture and the text sent must agree: a line has private parts exactly when Hide changes it.
    [Theory]
    [InlineData("Write to ana@example.com today")]
    [InlineData("Contul de iban 347828428 fa fii emis cu codul 3723")]
    [InlineData("Your code: 482 913")]
    [InlineData("Card 4111 1111 1111 1111 expires")]
    [InlineData("Hello Croitoru")]
    [InlineData("Nothing to see here")]
    [InlineData("Parola: hunter2")]
    public void Spans_agree_with_Hide(string line) =>
        (PersonalData.Spans(line, ["croitoru"]).Count > 0).ShouldBe(PersonalData.Hide(line, ["croitoru"]) != line);

    [Fact]
    public void An_account_number_after_the_word_iban_is_hidden_in_text_too() =>
        PersonalData.Hide("Contul de iban 347828428", []).ShouldBe("Contul de iban [IBAN]");
}
