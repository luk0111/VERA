using Vera.Core;
using Vera.Knowledge;

namespace Vera.Application.Tests;

public sealed class MainPlaceFinderTests
{
    private static readonly UiElement Window = new(0, "Window", "App", new ScreenRect(0, 0, 1000, 800), true, "window");

    [Fact]
    public void An_editors_page_is_found()
    {
        var page = Place(1, "Document", 0, 100, 1000, 650);

        Find("Notepad.exe", page, Place(2, "Edit", 700, 10, 200, 30)).ShouldBe(page);
    }

    [Fact]
    public void A_chats_message_box_is_the_one_at_the_bottom()
    {
        var message = Place(2, "Edit", 300, 740, 650, 40);

        Find("Slack.exe", Place(1, "Edit", 10, 10, 300, 30), message).ShouldBe(message);
    }

    [Fact]
    public void Two_big_places_are_left_to_the_model() =>
        Find("Notepad.exe", Place(1, "Document", 0, 100, 1000, 400), Place(2, "Document", 0, 350, 1000, 300)).ShouldBeNull();

    // 200 000 and 100 000 square pixels, then a little more than half.
    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void The_biggest_place_must_be_twice_the_next(int height, bool found) =>
        (Find("Slack.exe", Place(1, "Edit", 0, 450, 1000, 200), Place(2, "Edit", 0, 600, 1000, height)) is not null).ShouldBe(found);

    [Fact]
    public void An_app_without_a_main_place_is_left_to_the_model() =>
        Find("chrome.exe", Place(1, "Document", 0, 100, 1000, 650)).ShouldBeNull();

    [Fact]
    public void An_app_VERA_doesnt_know_is_left_to_the_model() =>
        Find("Shop.exe", Place(1, "Document", 0, 100, 1000, 650)).ShouldBeNull();

    [Fact]
    public void A_disabled_page_doesnt_count() =>
        Find("Notepad.exe", Place(1, "Document", 0, 100, 1000, 650) with { IsEnabled = false }).ShouldBeNull();

    [Fact]
    public void Something_that_takes_no_text_doesnt_count() =>
        Find("Notepad.exe", Place(1, "Button", 0, 100, 1000, 650)).ShouldBeNull();

    [Fact]
    public void A_web_page_isnt_a_place_to_write()
    {
        var body = Place(3, "Edit", 300, 300, 600, 200);

        Find("chrome.exe", "Notes - Google Docs - Google Chrome",
            Place(1, "Document", 0, 80, 1000, 720), Place(2, "Button", 300, 520, 80, 30), body).ShouldBe(body);
    }

    // Still opening, a web page has nothing in it yet, but it has its address.
    [Fact]
    public void A_web_page_with_nothing_in_it_yet_isnt_a_place_to_write() =>
        Find("chrome.exe", "Notes - Google Docs - Google Chrome",
            Place(1, "Document", 0, 80, 1000, 720) with { Value = "https://docs.google.com/document/d/1" }).ShouldBeNull();

    [Fact]
    public void A_blank_web_page_isnt_a_place_to_write() =>
        Find("chrome.exe", "Notes - Google Docs - Google Chrome",
            Place(1, "Document", 0, 80, 1000, 720) with { Value = "about:blank" }).ShouldBeNull();

    // For a check, the text VERA read on the page is listed too, as lines with numbers of their own.
    [Fact]
    public void The_text_on_a_page_doesnt_make_it_a_web_page()
    {
        var page = Place(1, "Document", 0, 100, 1000, 650);
        var line = new UiElement(2, TextLines.Role, "Dear Ana", new ScreenRect(20, 120, 90, 20), true, "Text:Dear Ana", "Dear Ana", ElementSource.Vision);

        Find("Notepad.exe", page, line).ShouldBe(page);
    }

    // A received message in a reading pane looks just like the body being written, so the model is asked.
    [Fact]
    public void An_email_is_left_to_the_model() =>
        Find("Outlook.exe", Place(1, "Document", 300, 100, 700, 650)).ShouldBeNull();

    // An editor's find or file name field may be over the middle of the window, when its page is disabled or looks like a web page.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_small_field_over_the_middle_isnt_an_editors_page(bool enabled) =>
        Find("Notepad.exe", Place(1, "Document", 0, 100, 1000, 650) with { IsEnabled = enabled }, Place(2, "Edit", 350, 390, 300, 25)).ShouldBeNull();

    [Theory]
    [InlineData("Password", "")]
    [InlineData("Parola", "")]

    // The adapters never read what is in a password field, so a field without a value may be one whatever its name is.
    [InlineData("", null)]
    public void A_password_field_is_never_the_main_place(string name, string? value) =>
        Find("Slack.exe", Place(1, "Edit", 300, 740, 650, 40) with { Name = name, Value = value }).ShouldBeNull();

    // Only a field hides what is in it: an editor's page has its file's name.
    [Fact]
    public void A_page_about_passwords_is_still_a_page()
    {
        var page = Place(1, "Document", 0, 100, 1000, 650) with { Name = "Password rules", Value = null };

        Find("winword.exe", page).ShouldBe(page);
    }

    // A box on the picture never has a value, and that says nothing about it.
    [Fact]
    public void A_field_on_the_picture_needs_no_value()
    {
        var message = Place(1, "Edit", 300, 740, 650, 40) with { Value = null, Source = ElementSource.Vision };

        Find("Slack.exe", message).ShouldBe(message);
    }

    [Fact]
    public void Without_the_window_nothing_is_found() =>
        MainPlaceFinder.Find([Place(1, "Document", 0, 100, 1000, 650)], App("Notepad.exe"), UiKnowledge.Default).ShouldBeNull();

    // The window is on a second monitor, left of the main one: 1000 wide and 900 high, with its middle at -500,450 and its lower third from 600.
    [Theory]
    [InlineData(-1000, 0, 1000, 900, WindowPart.Middle, true)]
    [InlineData(-500, 450, 10, 10, WindowPart.Middle, true)]
    [InlineData(-510, 440, 10, 10, WindowPart.Middle, false)]
    [InlineData(-1000, 0, 1000, 100, WindowPart.Middle, false)]
    [InlineData(-900, 590, 100, 20, WindowPart.Bottom, true)]
    [InlineData(-900, 580, 100, 20, WindowPart.Bottom, false)]
    [InlineData(-1000, 0, 1000, 900, WindowPart.Bottom, false)]
    [InlineData(-900, 10, 100, 20, WindowPart.Any, true)]
    public void A_part_is_counted_from_the_window(int x, int y, int width, int height, WindowPart part, bool isIn) =>
        MainPlaceFinder.IsIn(new ScreenRect(x, y, width, height), new ScreenRect(-1000, 0, 1000, 900), part).ShouldBe(isIn);

    private static UiElement? Find(string program, params UiElement[] elements) => Find(program, "", elements);

    private static UiElement? Find(string program, string title, params UiElement[] elements) =>
        MainPlaceFinder.Find([Window, .. elements], App(program, title), UiKnowledge.Default);

    private static AppKind App(string program, string title = "") => UiKnowledge.Default.AppOf(program, title);

    private static UiElement Place(int id, string role, int x, int y, int width, int height) =>
        new(id, role, $"{role} {id}", new ScreenRect(x, y, width, height), true, $"{role}{id}", "");
}
