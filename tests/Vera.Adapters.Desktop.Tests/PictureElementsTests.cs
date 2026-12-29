using Vera.Core;

namespace Vera.Adapters.Desktop.Tests;

public sealed class PictureElementsTests
{
    private static readonly ScreenText Email = Line("Email", 20, 50);
    private static readonly ScreenText Password = Line("Password", 20, 100);

    [Fact]
    public void A_click_uses_the_reading_from_before_it()
    {
        var app = new FakeWindow([Line("Save", 100, 100)], [Line("Saved!", 100, 100)]);
        var elements = app.Elements();

        elements.At(110, 105);
        var spot = elements.At(110, 105, app.Now);

        (spot!.Role, spot.Name).ShouldBe(("", "Save"));
        app.Reads.ShouldBe(1);
    }

    [Fact]
    public void A_click_while_the_text_is_being_read_uses_the_picture_from_before_it()
    {
        // The click on Save closed the dialog: reading again gives the text that was under it.
        var app = new FakeWindow([Line("Save", 100, 100)], [Line("Delete account", 100, 100)]);
        var elements = app.Elements();

        elements.At(110, 105);

        elements.At(110, 105, app.Now - 50)!.Name.ShouldBe("Save");
        app.Reads.ShouldBe(1);
    }

    [Fact]
    public void A_picture_taken_after_the_click_is_not_used()
    {
        var app = new FakeWindow([Line("Saved!", 100, 100)], [Line("Save", 100, 100)]);
        var elements = app.Elements();

        elements.At(110, 105);

        elements.At(110, 105, app.Now - 180)!.Name.ShouldBe("Save");
        app.Reads.ShouldBe(2);
    }

    [Fact]
    public void After_a_change_an_old_reading_is_not_used()
    {
        // A menu opened over the page: the click on it is not on what was there before.
        var app = new FakeWindow([Line("Document", 100, 100)], [Line("Open", 100, 100)]);
        var elements = app.Elements();
        elements.At(110, 105);

        elements.Changed(app.Now);
        app.Now += 50;

        elements.At(110, 105, app.Now)!.Name.ShouldBe("Open");
    }

    [Fact]
    public void Moving_after_a_change_looks_again()
    {
        var app = new FakeWindow([Email]) { Now = 700 };
        var elements = app.Elements();
        elements.At(0, 0);
        elements.Changed(1000);

        app.Now = 1100;
        elements.Look();
        app.Reads.ShouldBe(1);

        app.Now = 1160;
        elements.Look();
        app.Reads.ShouldBe(2);

        // That one is new enough.
        elements.Look();
        app.Reads.ShouldBe(2);

        app.Now += 501;
        elements.Look();
        app.Reads.ShouldBe(3);
    }

    [Fact]
    public void A_point_that_is_not_the_apps_is_nothing()
    {
        var app = new FakeWindow([Email]) { IsTheApps = false };
        var elements = app.Elements();

        elements.At(25, 55).ShouldBeNull();
        elements.At(25, 55, app.Now).ShouldBeNull();

        // Typing is still followed while the pointer is elsewhere.
        app.Reads.ShouldBe(1);
    }

    [Fact]
    public void A_window_that_cant_be_read_gives_a_nameless_spot()
    {
        var app = new FakeWindow([null]);

        var spot = app.Elements().At(25, 55, app.Now);

        (spot!.Role, spot.Name).ShouldBe(("IconNear", ""));
    }

    [Fact]
    public void Only_a_spot_without_text_needs_the_next_action()
    {
        var elements = new FakeWindow([Email]).Elements();

        elements.NeedsNext(new PictureSpot("IconNear", "Email", 1, 1)).ShouldBeTrue();
        elements.NeedsNext(new PictureSpot("IconNear", "", 1, 1)).ShouldBeTrue();
        elements.NeedsNext(new PictureSpot("", "Email", 1, 1)).ShouldBeFalse();
    }

    [Fact]
    public void Text_that_newly_appears_is_visible()
    {
        var app = new FakeWindow([Email], [Email, Line("john@test.com", 24, 78)]);

        Type(app, Spot("Email", 30, 84), "john@test.com").ShouldBe(new TypedInto("TextUnder", "Email", TypedAs.Visible));
    }

    [Fact]
    public void Dots_are_hidden()
    {
        var app = new FakeWindow([Password], [Password, Line("•••••••", 24, 128)]);

        Type(app, Spot("Password", 30, 134), "hunter2").ShouldBe(new TypedInto("TextUnder", "Password", TypedAs.Hidden));
    }

    [Fact]
    public void The_same_text_already_on_the_screen_doesnt_count()
    {
        ScreenText[] page = [Line("User", 20, 10), Line("admin", 24, 38), Line("Code", 20, 100)];
        var app = new FakeWindow(page, page);

        Type(app, Spot("Code", 30, 134), "admin").ShouldBe(new TypedInto("TextUnder", "Code", TypedAs.Hidden));
    }

    [Fact]
    public void A_user_name_showing_late_doesnt_give_the_password_away()
    {
        ScreenText[] form = [Line("User", 20, 10), Line("Code", 20, 100)];
        ScreenText[] late = [.. form, Line("admin", 24, 38)];
        var app = new FakeWindow(form, form, form, late);
        var elements = app.Elements();

        Type(app, elements, Spot("User", 30, 44), "admin").As.ShouldBe(TypedAs.Hidden);
        Type(app, elements, Spot("Code", 30, 134), "admin").As.ShouldBe(TypedAs.Hidden);
    }

    [Fact]
    public void A_user_name_misread_once_doesnt_give_the_password_away()
    {
        // The reading before the password got a letter wrong; the next one shows the user name again.
        ScreenText[] form = [Line("User", 20, 10), Line("Code", 20, 100)];
        ScreenText[] right = [.. form, Line("admin", 24, 38)];
        ScreenText[] wrong = [.. form, Line("admln", 24, 38)];
        var app = new FakeWindow(form, right, wrong, right);
        var elements = app.Elements();

        Type(app, elements, Spot("User", 30, 44), "admin").As.ShouldBe(TypedAs.Visible);
        Type(app, elements, Spot("Code", 30, 134), "admin").As.ShouldBe(TypedAs.Hidden);
    }

    [Fact]
    public void A_shown_password_is_still_hidden()
    {
        var app = new FakeWindow([Password], [Password, Line("hunter2", 24, 128)]);

        Type(app, Spot("Password", 30, 134), "hunter2").ShouldBe(new TypedInto("TextUnder", "Password", TypedAs.Hidden));
    }

    [Fact]
    public void A_shown_password_typed_after_Tab_is_still_hidden()
    {
        var app = new FakeWindow([Password], [Password, Line("hunter2", 24, 128)]);

        Type(app, null, "hunter2").ShouldBe(new TypedInto("TextUnder", "Password", TypedAs.Hidden));
    }

    [Theory]
    [InlineData("cat", "category", TypedAs.Hidden)]
    [InlineData("hello world", "hello  World", TypedAs.Visible)]
    [InlineData("hello world", "hello world x", TypedAs.Visible)]
    [InlineData("password", "Wrong password", TypedAs.Hidden)]
    [InlineData("   ", "hello", TypedAs.Hidden)]
    internal void Text_is_compared_by_whole_words(string typed, string shown, TypedAs expected)
    {
        var app = new FakeWindow([Email], [Email, Line(shown, 24, 78)]);

        Type(app, Spot("Email", 30, 84), typed).As.ShouldBe(expected);
    }

    [Fact]
    public void Nothing_shows_when_the_screen_before_the_typing_cant_be_read()
    {
        var app = new FakeWindow([null, [Email, Line("john", 24, 78)]]);

        Type(app, Spot("Email", 30, 84), "john").As.ShouldBe(TypedAs.Hidden);
    }

    [Fact]
    public void Text_seen_in_an_earlier_reading_counts()
    {
        // Enter closed the form before the text was asked about.
        var app = new FakeWindow([Email], [Email, Line("john", 24, 78)], [Line("Welcome", 200, 200)]);
        var elements = app.Elements();
        elements.At(0, 0);
        elements.TypingStarts();
        elements.At(0, 0);
        elements.At(0, 0);

        elements.Typed(Spot("Email", 30, 84), "john").ShouldBe(new TypedInto("TextUnder", "Email", TypedAs.Visible));
    }

    [Fact]
    public void Typing_after_Tab_is_named_by_where_it_shows()
    {
        var city = Line("City", 20, 100);
        var app = new FakeWindow([Email, city], [Email, city, Line("Iasi", 80, 100)]);

        Type(app, null, "Iasi").ShouldBe(new TypedInto("FieldNear", "City", TypedAs.Visible));
    }

    [Fact]
    public void Typing_in_a_dialog_a_click_opened_is_named_by_where_it_shows()
    {
        // File > Save as, then the name goes into the dialog's field, which already has the focus.
        ScreenText[] dialog = [Line("Edit", 60, 20), Line("File name:", 300, 400)];
        var app = new FakeWindow(dialog, [.. dialog, Line("report", 380, 400)]);

        Type(app, new PictureSpot("", "Save as", 70, 60), "report").ShouldBe(new TypedInto("FieldNear", "File name:", TypedAs.Visible));
    }

    [Fact]
    public void A_placeholder_names_the_field_not_the_text_typed_over_it()
    {
        var app = new FakeWindow([Line("Search", 100, 20)], [Line("cats", 100, 20)]);

        Type(app, new PictureSpot("", "Search", 160, 26), "cats").ShouldBe(new TypedInto("FieldNear", "Search", TypedAs.Visible));
    }

    [Fact]
    public void A_search_result_with_the_same_word_is_not_where_it_was_typed()
    {
        // Windows' search: the results open above the box, "Notepad" among them, also one that was there before.
        var recent = Line("Paint", 60, 300);
        var search = Line("Search", 100, 500);
        ScreenText[] found = [Line("Notepad", 60, 200), recent, Line("notepad", 100, 500)];

        Type(new FakeWindow([recent, search], found), new PictureSpot("", "Search", 110, 506), "notepad").Name.ShouldBe("Search");
        Type(new FakeWindow([recent, search], found), null, "notepad").Name.ShouldBe("Search");
    }

    [Fact]
    public void Typing_a_password_after_Tab_is_named_by_the_password_line()
    {
        var app = new FakeWindow([Email, Password], [Email, Password, Line("•••", 24, 128)]);

        Type(app, null, "hunter2").ShouldBe(new TypedInto("FieldNear", "Password", TypedAs.Hidden));
    }

    [Theory]
    [InlineData("tester", "tested")]
    [InlineData("hello", "hellol")]
    [InlineData("Anna", "Ann")]
    [InlineData("user1", "userll")]
    [InlineData("maria pop", "maria pod")]
    public void The_text_cursor_read_as_part_of_the_last_word_does_not_hide_the_text(string typed, string shown)
    {
        // As Windows reads them with the cursor right after the text (seen 2026-12-23).
        var app = new FakeWindow([Email], [Email, Line(shown, 24, 78)]);

        Type(app, Spot("Email", 30, 84), typed).As.ShouldBe(TypedAs.Visible);
    }

    [Fact]
    public void A_word_like_the_password_elsewhere_on_the_screen_does_not_show_it()
    {
        // "Welcome" appears after signing in with the password "Welcome1".
        ScreenText[] after = [Line("Welcome!", 200, 200), Line("Welcome", 200, 300)];

        Type(new FakeWindow([Email], after), null, "Welcome1").As.ShouldBe(TypedAs.Hidden);
        Type(new FakeWindow([Email], after), Spot("Email", 30, 84), "Welcome1").As.ShouldBe(TypedAs.Hidden);
    }

    [Fact]
    public void A_user_name_that_shows_late_does_not_show_a_password_like_it()
    {
        var app = new FakeWindow([Email], [Email, Line("admin", 24, 78)], [Email], [Email, Line("adminl", 24, 78)]);
        var elements = app.Elements();
        Type(app, elements, Spot("Email", 30, 84), "admin").As.ShouldBe(TypedAs.Visible);

        Type(app, elements, Spot("Email", 30, 84), "admin1").As.ShouldBe(TypedAs.Hidden);
    }

    [Fact]
    public void A_hidden_user_name_that_shows_late_does_not_show_a_password_like_it()
    {
        var app = new FakeWindow([Email], [Email], [Email], [Email, Line("adminl", 24, 78)]);
        var elements = app.Elements();
        Type(app, elements, Spot("Email", 30, 84), "admin").As.ShouldBe(TypedAs.Hidden);

        Type(app, elements, Spot("Email", 30, 84), "admin1").As.ShouldBe(TypedAs.Hidden);
    }

    [Theory]
    [InlineData("Password", 15, 161)]
    [InlineData("https://example.com/reset-password-and-sign-in-again", 61, 85)]
    public void A_password_word_nearest_to_the_click_does_not_hide_what_another_field_shows(string text, int x, int y)
    {
        // A click in the middle of a wide, empty field: the text nearest to it isn't the field's label (seen 2026-12-23).
        ScreenText[] page = [Line("User", 15, 115), Line(text, x, y)];
        var app = new FakeWindow(page, page, [.. page, Line("tester", 62, 115)]);
        var elements = app.Elements();
        var clicked = elements.At(160, 123)!;
        clicked.Name.ShouldBe(text);

        Type(app, elements, clicked, "tester").ShouldBe(new TypedInto("FieldNear", "User", TypedAs.Visible));
    }

    [Fact]
    public void A_shown_password_typed_over_its_placeholder_is_still_hidden()
    {
        // The placeholder names the field; the text left of it doesn't.
        var user = Line("User", 15, 115);
        var app = new FakeWindow([user, Line("Password", 80, 115)], [user, Line("hunter2", 80, 115)]);

        Type(app, new PictureSpot("", "Password", 100, 120), "hunter2").As.ShouldBe(TypedAs.Hidden);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_wheel_counts_only_over_the_app(bool isTheApps)
    {
        new FakeWindow { IsTheApps = isTheApps }.Elements().IsOver(10, 10).ShouldBe(isTheApps);
    }

    [Fact]
    public void Text_that_was_in_the_field_does_not_name_it()
    {
        // Ctrl+A in a filled field, then new text: selected "tester" is read as "este".
        var user = Line("User", 8, 100);
        var app = new FakeWindow([user, Line("este", 51, 100)], [user, Line("admin", 46, 100)]);

        Type(app, Spot("User tester", 120, 106), "admin").ShouldBe(new TypedInto("FieldNear", "User", TypedAs.Visible));
    }

    [Fact]
    public void A_password_after_Tab_is_named_by_its_label_not_by_a_longer_text_about_passwords()
    {
        var app = new FakeWindow([Line("https://example.com/password/login", 60, 20), Email, Password]);

        Type(app, null, "hunter2").Name.ShouldBe("Password");
    }

    [Fact]
    public void Text_that_shows_nowhere_and_was_typed_nowhere_known_has_no_name()
    {
        var app = new FakeWindow([Email]);

        Type(app, null, "hunter2").ShouldBe(new TypedInto("FieldNear", "", TypedAs.Hidden));
    }

    [Fact]
    public void A_line_under_the_last_one_is_a_next_line()
    {
        var app = new FakeWindow([], [Line("a", 20, 50)], [Line("a", 20, 50)], [Line("a", 20, 50), Line("b", 20, 66)]);
        var elements = app.Elements();

        Type(app, elements, null, "a").As.ShouldBe(TypedAs.Visible);
        Type(app, elements, null, "b").As.ShouldBe(TypedAs.NextLine);
    }

    private static TypedInto Type(FakeWindow app, PictureSpot? clicked, string text) => Type(app, app.Elements(), clicked, text);

    // One reading before the typing, and one more when it is asked about.
    private static TypedInto Type(FakeWindow app, PictureElements elements, PictureSpot? clicked, string text)
    {
        elements.Changed(app.Now);
        app.Now += 50;
        elements.TypingStarts();
        return elements.Typed(clicked, text);
    }

    private static PictureSpot Spot(string near, int x, int y) => new("IconNear", near, x, y);

    private static ScreenText Line(string text, int x, int y) => new(text, new ScreenRect(x, y, text.Length * 6, 12), 1);

    /// <summary>Gives the readings in order, then the last one again (null: the window can't be read). Each takes 200 ms on its clock, the first 50 for the picture.</summary>
    private sealed class FakeWindow(params ScreenText[]?[] readings) : IPictureWindow
    {
        public long Now { get; set; } = 1000;

        public int Reads { get; private set; }

        public bool IsTheApps { get; init; } = true;

        public PictureElements Elements() => new(this, () => Now);

        public bool IsAt(int x, int y) => IsTheApps;

        public Task<IReadOnlyList<ScreenText>?> ReadAsync(Action taken)
        {
            Now += 50;
            taken();
            Now += 150;
            return Task.FromResult<IReadOnlyList<ScreenText>?>(readings[Math.Min(Reads++, readings.Length - 1)]);
        }
    }
}
