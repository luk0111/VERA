namespace Vera.Knowledge.Tests;

public class AppKindTests
{
    private const string Good = """{ "id": "a", "name": "one", "programs": ["prog"], "sites": ["site"] }""";

    [Theory]
    [InlineData("Notepad.exe", "text-editor")]
    [InlineData("WINWORD.EXE", "text-editor")]
    [InlineData("TextEdit", "text-editor")]
    [InlineData("Slack", "chat")]
    [InlineData("Calculator", "unknown")]
    [InlineData("", "unknown")]
    public void The_program_says_what_kind_of_app_it_is(string program, string id) =>
        UiKnowledge.Default.AppOf(program, "").Id.ShouldBe(id);

    [Theory]
    [InlineData("Inbox (3) - me - Gmail - Google Chrome", "email")]
    [InlineData("(2) WhatsApp - Google Chrome", "chat")]
    [InlineData("How to use Slack - Google Search - Google Chrome", "browser")]
    [InlineData("Budget – Google Sheets — Mozilla Firefox", "spreadsheet")]
    [InlineData("(1) Discord | #general | My server - Google Chrome", "chat")]
    [InlineData("Gmail - a - b - c - d", "browser")]
    public void In_a_browser_the_site_counts(string title, string id) =>
        UiKnowledge.Default.AppOf("chrome.exe", title).Id.ShouldBe(id);

    [Theory]
    [InlineData("New Tab - Google Chrome", "New Tab")]
    [InlineData("Cat - Wikipedia - Google Chrome", "Cat - Wikipedia")]
    [InlineData("Google Chrome - Wikipedia - Google Chrome", "Google Chrome - Wikipedia")]
    [InlineData("New Tab - Google Chrome - Ana", "New Tab")]
    [InlineData("New tab - Personal - Microsoft\u200b Edge", "New tab")]
    [InlineData("Settings - Profile 2 - Microsoft Edge", "Settings")]
    [InlineData("Cat - Wikipedia - Microsoft Edge", "Cat - Wikipedia")]
    [InlineData("New Tab - Chromium", "New Tab")]
    [InlineData("New Tab - Brave", "New Tab")]
    [InlineData("Cat \u2014 Mozilla Firefox", "Cat")]
    [InlineData("Google Chrome", "")]
    [InlineData("Google Chrome - Wikipedia", "Google Chrome - Wikipedia")]
    [InlineData("Download Google Chrome", "Download Google Chrome")]
    [InlineData("Personal", "Personal")]
    [InlineData("", "")]
    public void A_browsers_own_name_is_left_out_of_a_title(string title, string rest) =>
        UiKnowledge.Default.WithoutBrowser(title).ShouldBe(rest);

    [Theory]
    [InlineData("chrome.exe", true)]
    [InlineData("Safari", true)]
    [InlineData("vivaldi.exe", true)]
    [InlineData("Chromium", true)]
    [InlineData("Notepad.exe", false)]
    [InlineData("Slack", false)]
    [InlineData("", false)]
    public void A_mail_site_is_still_in_a_browser(string program, bool browser) =>
        UiKnowledge.Default.IsBrowser(program).ShouldBe(browser);

    [Theory]
    [InlineData("")]
    [InlineData(" - ")]
    [InlineData(" -  | – — - | ")]
    [InlineData("()")]
    [InlineData("(((((((( - (1")]
    public void An_odd_title_is_just_a_page_in_the_browser(string title) =>
        UiKnowledge.Default.AppOf("chrome", title).Id.ShouldBe("browser");

    [Fact]
    public void A_very_long_title_is_read_too()
    {
        var long_ = string.Concat(Enumerable.Repeat("(1) - ", 200_000));

        UiKnowledge.Default.AppOf("chrome", long_).Id.ShouldBe("browser");
        UiKnowledge.Default.AppOf("chrome", long_ + "Gmail").Id.ShouldBe("email");
    }

    [Fact]
    public void A_file_name_in_an_editor_doesnt_count() =>
        UiKnowledge.Default.AppOf("notepad.exe", "Gmail - Notepad").Id.ShouldBe("text-editor");

    [Theory]
    [InlineData("the Document", true)]
    [InlineData("the app", true)]
    [InlineData("the main writing area", true)]
    [InlineData("\"page\"", true)]
    [InlineData("the “Editor”", true)]
    [InlineData("an application", true)]
    [InlineData("a window", true)]
    [InlineData("main page", true)]
    [InlineData("the search field", false)]
    [InlineData("the page.", true)]
    [InlineData("the text editor", true)]
    [InlineData("\"the main writing area.\"", true)]
    [InlineData("the “Editor”.", true)]
    [InlineData(".", false)]
    [InlineData("the document list", false)]
    [InlineData("the Save button", false)]
    [InlineData("there", false)]
    [InlineData("\tthe page\r\n", true)]
    [InlineData("\n\"the page\"\t", true)]
    [InlineData("\"\tthe page\n\"", true)]
    [InlineData("", false)]
    public void Words_for_the_main_place(string description, bool means) =>
        UiKnowledge.Default.MeansMainPlace(description).ShouldBe(means);

    [Theory]
    [InlineData("the app", false)]
    [InlineData("an application", false)]
    [InlineData("\"the window\"", false)]
    [InlineData("the main writing area", true)]
    [InlineData("the page", true)]
    [InlineData("main page", true)]
    public void In_a_check_the_apps_own_name_means_the_whole_window(string description, bool means) =>
        UiKnowledge.Default.MeansMainPlace(description, appMeansIt: false).ShouldBe(means);

    [Theory]
    [InlineData("the address bar", true)]
    [InlineData("Address Bar", true)]
    [InlineData("\"address and search bar\"", true)]
    [InlineData("the URL bar", true)]
    [InlineData("the browser's address bar", true)]
    [InlineData("the address bar at the top", true)]
    [InlineData("the address bar at the top of the window", true)]
    [InlineData("the browser's URL bar", true)]
    [InlineData("the Chrome address bar", true)]
    [InlineData("Microsoft Edge's address bar", true)]
    [InlineData("the address bar in Firefox", true)]
    [InlineData("the address bar of the browser", true)]
    [InlineData("bara de adrese", true)]
    [InlineData("bara de adresă a browserului", true)]
    [InlineData("bara de adresa din Chrome", true)]
    [InlineData("the address bar of the page", false)]
    [InlineData("the address bar in the form", false)]
    [InlineData("the shop's address bar", false)]
    [InlineData("the browser", false)]
    [InlineData("bara de căutare", false)]
    [InlineData("the search bar at the top", false)]
    [InlineData("the search bar", false)]
    [InlineData("the search box", false)]
    [InlineData("the address field", false)]
    [InlineData("the address", false)]
    [InlineData("the address bar's menu", false)]
    [InlineData("", false)]
    public void Words_for_the_address_bar(string description, bool means) =>
        UiKnowledge.MeansAddressBar(description).ShouldBe(means);

    // An editor's page is where its text is written; a chat's page is its messages.
    [Theory]
    [InlineData("notepad", "the page", false, true)]
    [InlineData("notepad", "the app", false, false)]
    [InlineData("notepad", "the app", true, true)]
    [InlineData("slack", "the page", false, false)]
    [InlineData("slack", "main page", false, false)]
    [InlineData("slack", "the main writing area", false, true)]
    [InlineData("slack", "\"Main writing area\"", false, true)]
    [InlineData("slack", "the page", true, true)]
    [InlineData("chrome", "the page", false, false)]
    public void Only_typed_into_or_in_an_editor_does_the_page_mean_the_main_place(string program, string description, bool types, bool means) =>
        UiKnowledge.Default.MeansMainPlace(description, UiKnowledge.Default.AppOf(program, "x"), types).ShouldBe(means);

    [Fact]
    public void The_apps_that_come_with_VERA_have_their_name_and_place_to_write() =>
        UiKnowledge.Default.Apps.Select(a => (a.Id, a.Name, a.IsBrowser, a.Writes)).ShouldBe(
        [
            ("browser", "web browser", true, null),
            ("chat", "chat app", false, new MainPlace(WindowPart.Bottom, "the message box at the bottom")),
            ("email", "email app", false, new MainPlace(WindowPart.Any, "the body of the message being written, below the subject")),
            ("file-manager", "file manager", false, null),
            ("spreadsheet", "spreadsheet", false, null),
            ("text-editor", "text editor", false, new MainPlace(WindowPart.Middle, "the big page in the middle, even when it is empty")),
        ], ignoreOrder: true);

    [Theory]
    [InlineData("text-editor", "notepad,notepad++,textedit,wordpad,winword,microsoft word", "google docs")]
    [InlineData("chat", "whatsapp,whatsapp.root,ms-teams,teams,microsoft teams,slack,discord,telegram",
        "whatsapp,slack,discord,telegram,telegram web,microsoft teams")]
    [InlineData("email", "outlook,olk,microsoft outlook,thunderbird,mail", "gmail,outlook")]
    [InlineData("spreadsheet", "excel,microsoft excel,numbers", "google sheets")]
    [InlineData("browser", "chrome,google chrome,msedge,microsoft edge,firefox,safari,opera,brave,brave browser,arc,vivaldi,chromium,zen,librewolf,waterfox,iexplore", "")]
    [InlineData("file-manager", "explorer,finder", "")]
    public void The_apps_that_come_with_VERA_have_their_programs_and_sites(string id, string programs, string sites)
    {
        var app = UiKnowledge.Default.Apps.Single(a => a.Id == id);

        app.Programs.ShouldBe(programs.Split(',', StringSplitOptions.RemoveEmptyEntries));
        app.Sites.ShouldBe(sites.Split(',', StringSplitOptions.RemoveEmptyEntries));
    }

    [Theory]
    [InlineData("{ \"id\": ")]
    [InlineData("null")]
    [InlineData("""{ "id": "b", "name": "x", "colour": "red" }""")]
    [InlineData("""{ "name": "x" }""")]
    [InlineData("""{ "id": "b" }""")]
    [InlineData("""{ "id": " ", "name": "x" }""")]
    [InlineData("""{ "id": "b", "name": "x", "programs": [null] }""")]
    [InlineData("""{ "id": "b", "name": "x", "sites": [" "] }""")]
    [InlineData("""{ "id": "b", "name": "x", "programs": ["PROG"] }""")]
    [InlineData("""{ "id": "b", "name": "x", "sites": ["Site"] }""")]
    [InlineData("""{ "id": "b", "name": "x", "writes": { "part": "top", "description": "y" } }""")]
    [InlineData("""{ "id": "b", "name": "x", "writes": { "part": 1, "description": "y" } }""")]
    [InlineData("""{ "id": "b", "name": "x", "writes": { "part": "middle, bottom", "description": "y" } }""")]
    [InlineData("""{ "id": "b", "name": "x", "writes": { "description": "y" } }""")]
    [InlineData("""{ "id": "b", "name": "x", "writes": { "part": "any" } }""")]
    [InlineData("""{ "id": "b", "name": "x", "writes": { "part": "any", "description": "y", "size": 1 } }""")]
    public void An_app_file_that_isnt_right_is_named(string json) =>
        Should.Throw<FormatException>(() => UiKnowledge.Read([], [("good.json", Good), ("bad.json", json)]))
            .Message.ShouldStartWith("bad.json");

    [Fact]
    public void A_word_may_be_a_program_of_one_app_and_a_site_of_another() =>
        UiKnowledge.Read([], [("good.json", Good), ("other.json", """{ "id": "b", "name": "x", "programs": ["site"], "sites": ["prog"] }""")])
            .Apps.Count.ShouldBe(2);
}
