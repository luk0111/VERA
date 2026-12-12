namespace Vera.Llm.Tests;

/// <summary>What kinds of private things a text holds, and leaving the kinds the tester chose to send.</summary>
public sealed class PersonalDataKindsTests
{
    private static readonly HashSet<PrivateKind> None = [];

    [Fact]
    public void The_kinds_in_a_line_are_found() =>
        PersonalData.Kinds("Contul de iban 347828428 fa fii emis cu codul 3723", []).ShouldBe(new HashSet<PrivateKind> { PrivateKind.Iban, PrivateKind.Code }, ignoreOrder: true);

    [Theory]
    [InlineData("Signed in as [email]", PrivateKind.Email)]
    [InlineData("[hidden]", PrivateKind.LoginValue)]
    [InlineData("Your code: [code]", PrivateKind.Code)]
    [InlineData("Hello Croitoru", PrivateKind.HideWord)]
    [InlineData("Your new password is Summer2026!", PrivateKind.Password)]
    [InlineData("Call +40 721 234 567", PrivateKind.Phone)]
    [InlineData("Card 4111 1111 1111 1111", PrivateKind.CardNumber)]
    public void Each_kind_is_named(string text, PrivateKind kind) => PersonalData.Kinds(text, ["croitoru"]).ShouldBe([kind]);

    [Fact]
    public void Nothing_private_has_no_kinds() => PersonalData.Kinds("Item added to cart.", []).ShouldBeEmpty();

    [Fact]
    public void A_kind_the_tester_sends_is_left_as_it_is() =>
        PersonalData.Hide("Write to ana@example.com, code 482913", [], new HashSet<PrivateKind> { PrivateKind.Email }).ShouldBe("Write to ana@example.com, code [code]");

    [Fact]
    public void Spans_skip_a_kind_the_tester_sends()
    {
        const string line = "Contul de iban 347828428 fa fii emis cu codul 3723";

        var spans = PersonalData.Spans(line, [], new HashSet<PrivateKind> { PrivateKind.Code });

        spans.Select(s => line.Substring(s.Start, s.Length)).ShouldBe(["347828428"]);
    }

    [Fact]
    public void A_login_value_the_tester_sends_stays_in_the_app_data()
    {
        const string message = """<app>{"elements":[{"name":"Username","value":"jane"}]}</app>""";

        PersonalData.HideInAppData(message, [], new HashSet<PrivateKind> { PrivateKind.LoginValue }).ShouldContain("jane");
        PersonalData.HideInAppData(message, [], None).ShouldNotContain("jane");
    }
}
