namespace Vera.Adapters.Mac.Tests;

public sealed class MacHostTests
{
    [Theory]
    [InlineData("/Applications/VERA.app/Contents/MacOS/", true)]
    [InlineData("/Users/someone/VERA/src/Vera.Desktop/bin/Debug/net10.0/", false)]
    public void VERA_knows_if_it_was_opened_as_an_app(string folder, bool isApp) => MacHost.IsInApp(folder).ShouldBe(isApp);

    [Fact]
    public void The_app_is_found_from_its_folder() => MacHost.AppOf("/Applications/VERA.app/Contents/MacOS/").ShouldBe("/Applications/VERA.app");
}
