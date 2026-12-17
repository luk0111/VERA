namespace Vera.Adapters.Mac.Tests;

/// <summary>
/// Chromium browsers (Chrome, Opera, Edge, Brave, Arc) and Electron apps show a page's contents only to a program that asks for them;
/// without asking, VERA saw only the browser's own buttons.
/// </summary>
public sealed class ShowWebPagesTests
{
    [Fact]
    public void VERA_asks_the_app_to_show_its_pages()
    {
        var asked = new List<string>();

        MacAdapter.AskToShowWebPages(attribute =>
        {
            asked.Add(attribute);
            return 0;
        });

        asked.ShouldBe(["AXManualAccessibility"]);
    }

    // Most apps don't know the attribute; that is no error.
    [Fact]
    public void An_app_that_does_not_know_the_request_is_left_as_it_is() =>
        Should.NotThrow(() => MacAdapter.AskToShowWebPages(_ => -25205));
}
