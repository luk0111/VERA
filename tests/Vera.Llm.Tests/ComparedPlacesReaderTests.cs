using System.Text.Json;

using Shouldly;

using Vera.Core;

namespace Vera.Llm.Tests;

public sealed class ComparedPlacesReaderTests
{
    [Fact]
    public void The_places_and_the_letter_of_the_choice()
    {
        var compared = Read("""
            {"places": [{"id": "A", "what": "the search box in the page", "would": "search Google"}, {"id": "B", "what": "the address bar", "would": "open the site"}],
             "choice": "B", "sure": true, "pick": 7}
            """).ShouldNotBeNull();

        compared.Places.ShouldBe([new PlaceOption("the search box in the page", "search Google"), new PlaceOption("the address bar", "open the site")]);
        compared.Choice.ShouldBe(1);
        compared.Sure.ShouldBeTrue();
        compared.Other.ShouldBe(new PlaceOption("the search box in the page", "search Google"));
    }

    [Theory]
    [InlineData("""{"places": [{"id": "A", "what": "x", "would": "y"}], "choice": "a", "sure": false}""", 0, false)]
    [InlineData("""{"places": [{"id": "A", "what": "x", "would": "y"}], "choice": "A"}""", 0, true)]
    [InlineData("""{"places": [{"what": "x", "would": "y"}, {"what": "z", "would": "y"}], "choice": "B", "sure": "no"}""", 1, true)]
    [InlineData("""{"places": [{"id": "B", "what": "x", "would": "y"}, {"id": "A", "what": "z", "would": "y"}], "choice": "A"}""", 1, true)]
    public void Small_differences_are_read(string json, int choice, bool sure)
    {
        var compared = Read(json).ShouldNotBeNull();

        compared.Choice.ShouldBe(choice);
        compared.Sure.ShouldBe(sure);
    }

    // The answer itself still counts without them.
    [Theory]
    [InlineData("""{"pick": 1}""")]
    [InlineData("""{"places": [], "choice": "A"}""")]
    [InlineData("""{"places": "A", "choice": "A"}""")]
    [InlineData("""{"places": ["the button"], "choice": "A"}""")]
    [InlineData("""{"places": [{"id": "A", "what": "x", "would": "y"}], "choice": "B"}""")]
    [InlineData("""{"places": [{"id": "A", "what": "x", "would": "y"}], "choice": 7}""")]
    [InlineData("""{"places": [{"id": "A", "what": "x", "would": "y"}]}""")]
    [InlineData("""{"places": [{"id": "A", "what": "", "would": "y"}], "choice": "A"}""")]
    [InlineData("""{"places": [{"id": "A", "what": "x"}], "choice": "A"}""")]
    public void What_cant_be_read_is_nothing(string json) => Read(json).ShouldBeNull();

    [Fact]
    public void Only_three_places_and_short_words_are_kept()
    {
        var places = string.Join(", ", "ABCDE".Select(id => $$"""{"id": "{{id}}", "what": "{{new string('w', 200)}}", "would": "does\n this"}"""));

        var compared = Read($$"""{"places": [{{places}}], "choice": "C"}""").ShouldNotBeNull();

        compared.Places.Count.ShouldBe(3);
        compared.Places[0].ShouldBe(new PlaceOption(new string('w', 80), "does this"));
        Read($$"""{"places": [{{places}}], "choice": "E"}""").ShouldBeNull();
    }

    private static ComparedPlaces? Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ComparedPlacesReader.Read(document.RootElement);
    }
}
