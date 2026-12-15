using Vera.Llm.Sensitive;

namespace Vera.Llm.Tests;

/// <summary>All numbers here are made up.</summary>
public sealed class SensitiveKeywordsTests
{
    [Theory]
    [InlineData("AWB: 1234567890", "AWB", "Number")]
    [InlineData("Parolă: abc", "Parolă", "Text")]
    [InlineData("parola", "parola", "Text")]
    [InlineData("pass word", "pass word", "Text")]
    [InlineData("Nr. card 4111", "Nr. card", "Number")]
    [InlineData("CNP 1960101123456", "CNP", "Number")]
    [InlineData("Tracking number: X1", "Tracking number", "Number")]
    [InlineData("Număr de urmărire 123", "Număr de urmărire", "Number")]
    [InlineData("Adresa: Str. Lalelelor 3", "Adresa", "Text")]
    [InlineData("IBAN RO49 AAAA", "IBAN", "Number")]
    [InlineData("API key: abc", "API key", "Text")]
    public void Keyword_is_found(string line, string keyword, string kind)
    {
        var match = SensitiveKeywords.FindIn(line, []).ShouldNotBeNull();
        match.Kind.ToString().ShouldBe(kind);
        match.End.ShouldBe(line.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) + keyword.Length);
    }

    [Theory]
    [InlineData("Total 120 lei")]
    [InlineData("Nr. 5 din 12")]
    [InlineData("Comanda trimisă")]
    [InlineData("Cardinal settings")]
    public void Ordinary_lines_have_no_keyword(string line) => SensitiveKeywords.FindIn(line, []).ShouldBeNull();

    [Fact]
    public void A_company_word_is_a_text_keyword() =>
        SensitiveKeywords.FindIn("Cod client: ABC", ["cod client"]).ShouldNotBeNull().Kind.ShouldBe(ValueKind.Text);

    [Fact]
    public void Blank_company_words_are_ignored() => SensitiveKeywords.FindIn("Total 120 lei", ["", "  "]).ShouldBeNull();
}
