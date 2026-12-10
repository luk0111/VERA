using Vera.Vision.Steps;

namespace Vera.Vision.Tests;

public sealed class StepFactoryTests
{
    private static readonly Dictionary<string, string> None = [];

    [Fact]
    public void Names_are_case_insensitive() =>
        StepFactory.Create(new StepSpec("grayscale", None)).Name.ShouldBe("Grayscale");

    [Fact]
    public void An_unknown_step_is_named_in_the_error()
    {
        var error = Should.Throw<ArgumentException>(() => StepFactory.Create(new StepSpec("Blurr", None)));

        error.Message.ShouldContain("Blurr");
        error.Message.ShouldContain("Grayscale");
    }

    [Theory]
    [InlineData("wide")]
    [InlineData("0")]
    [InlineData("1.5")]
    public void A_bad_parameter_is_named_in_the_error(string value)
    {
        var error = Should.Throw<ArgumentException>(() => StepFactory.Create(new StepSpec("Resize", new Dictionary<string, string> { ["MaxWidth"] = value })));

        error.Message.ShouldContain("MaxWidth");
        error.Message.ShouldContain(value);
    }

    [Fact]
    public void Defaults_are_used_when_a_parameter_is_missing()
    {
        StepFactory.Create(new StepSpec("Resize", None)).ShouldBeOfType<ResizeStep>().MaxWidth.ShouldBe(1280);
        StepFactory.Create(new StepSpec("Contrast", None)).ShouldBeOfType<ContrastStep>().Amount.ShouldBe(1.5);
    }

    [Fact]
    public void Parameters_are_read_whatever_their_case() =>
        StepFactory.Create(new StepSpec("Contrast", new Dictionary<string, string> { ["amount"] = "2" })).Parameters["Amount"].ShouldBe("2");

    [Fact]
    public void An_unknown_parameter_is_named_in_the_error()
    {
        var error = Should.Throw<ArgumentException>(() => StepFactory.Create(new StepSpec("Resize", new Dictionary<string, string> { ["MaxWdith"] = "800" })));

        error.Message.ShouldContain("MaxWdith");
        error.Message.ShouldContain("MaxWidth");
    }

    [Fact]
    public void A_step_without_parameters_rejects_any() =>
        Should.Throw<ArgumentException>(() => StepFactory.Create(new StepSpec("Grayscale", new Dictionary<string, string> { ["MaxWidth"] = "1280" })))
            .Message.ShouldContain("takes none");
}
