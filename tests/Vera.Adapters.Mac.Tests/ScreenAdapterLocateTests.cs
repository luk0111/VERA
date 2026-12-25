using Microsoft.Extensions.Time.Testing;

using SkiaSharp;

using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Input;
using Vera.Vision.Detection;

namespace Vera.Adapters.Mac.Tests;

/// <summary>Pure Computer Vision with OCR: the window is read without a model, and the model is asked "where is X?" for one element at a time.</summary>
public sealed class ScreenAdapterLocateTests
{
    private static readonly ScreenRect WindowPoints = new(100, 200, 400, 300);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly FakeTimeProvider _time = new();
    private readonly FakeGeometry _geometry = new();
    private readonly FakeLocator _locator = new();

    private readonly FakeDetector _detector = new(
        new DetectedElement(VisionRoles.ReadText, "Save", new ScreenRect(20, 20, 100, 40)),
        new DetectedElement(VisionRoles.ReadText, "Cancel", new ScreenRect(140, 20, 100, 40)));

    [Fact]
    public async Task A_picked_candidate_is_returned_as_it_is()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        var state = await ReadAsync(adapter);
        var save = state.Elements.Single(e => e.Name == "Save");
        _locator.Answers.Enqueue(new Picked(save.Id, "It says Save"));

        var result = await adapter.LocateAsync("the Save button", LocateCare.Act, wantsField: false, Ct);

        result.ShouldBe(new LocateResult(save, "It says Save", false));
        var question = _locator.Questions.ShouldHaveSingleItem();
        question.What.ShouldBe("the Save button");
        question.WindowTitle.ShouldBe("Demo");
        question.ScreenshotPng.ToArray().ShouldBe(state.ScreenshotPng.ToArray());

        // Numbered as in the reading, with the box in the picture's pixels, not the screen's.
        question.Candidates.ShouldBe([new LocateCandidate(save.Id, "Save", new ScreenRect(20, 20, 100, 40))]);
    }

    // Everything read goes with the question, never to the model, so a secret the app shows on any line can be painted over first.
    [Fact]
    public async Task The_question_carries_every_line_read_for_covering()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        var state = await ReadAsync(adapter);
        _locator.Answers.Enqueue(new NotThere("No"));

        await adapter.LocateAsync("the Save button", LocateCare.Act, wantsField: false, Ct);

        var cancel = state.Elements.Single(e => e.Name == "Cancel");
        _locator.Questions.ShouldHaveSingleItem().Shown.ShouldNotBeNull().ShouldContain(new LocateCandidate(cancel.Id, "Cancel", new ScreenRect(140, 20, 100, 40)));
    }

    // OCR reads a menu bar as one line: "File" is clicked on its own word, not in the line's middle ("Selection").
    [Fact]
    public async Task The_word_a_description_names_is_clicked_not_the_middle_of_its_line()
    {
        var screen = new FakeScreen();
        var cache = new VisionReadingCache();
        IReadOnlyList<TextPiece> words =
        [
            new(0, 4, new ScreenRect(20, 20, 30, 16)), new(5, 4, new ScreenRect(60, 20, 30, 16)),
            new(10, 9, new ScreenRect(100, 20, 70, 16)), new(20, 4, new ScreenRect(180, 20, 30, 16)),
        ];
        var menu = new FakeDetector(new DetectedElement(VisionRoles.ReadText, "File Edit Selection View", new ScreenRect(20, 20, 190, 16), words));
        await using var adapter = await StartedAsync(screen, menu, cache);
        var line = (await ReadAsync(adapter)).Elements.Single(e => e.Id == 1);

        var file = adapter.Narrow(line, "File").ShouldNotBeNull();
        await adapter.ClickAsync(ActionTarget.Element(file.Id), ClickKind.Left, Ct);

        file.Bounds.ShouldBe(new ScreenRect(120, 220, 30, 16));
        file.Name.ShouldBe("File");
        file.Role.ShouldBe(VisionRoles.ReadText);
        screen.Clicks.ShouldBe([(35, 28)]);
        adapter.Narrow(line, "File Edit Selection View").ShouldBeNull();

        // Another adapter reusing the reading of the same picture knows the words too.
        await using var second = await StartedAsync(screen, menu, cache);
        var again = (await ReadAsync(second)).Elements.Single(e => e.Id == 1);
        second.Narrow(again, "View").ShouldNotBeNull().Bounds.ShouldBe(new ScreenRect(280, 220, 30, 16));
    }

    [Fact]
    public async Task A_line_without_word_places_is_not_narrowed()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        var save = (await ReadAsync(adapter)).Elements.Single(e => e.Name == "Save");

        adapter.Narrow(save, "Save").ShouldBeNull();
    }

    [Fact]
    public async Task A_box_becomes_a_new_numbered_element_that_can_be_clicked()
    {
        var screen = new FakeScreen();
        await using var adapter = await StartedAsync(screen);
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), "The X at the top"));

        var result = await adapter.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        var element = result.Element.ShouldNotBeNull();
        element.ShouldBe(new UiElement(3, "Button", "Close", new ScreenRect(400, 210, 20, 20), true, "vision:Button:Close", Source: ElementSource.Vision));
        result.Reason.ShouldBe("The X at the top");
        result.GaveUp.ShouldBeFalse();
        adapter.Latest.ShouldNotBeNull().Elements[^1].ShouldBe(element);

        await adapter.ClickAsync(ActionTarget.Element(3), ClickKind.Left, Ct);

        screen.Clicks.ShouldBe([(310, 20)]);
    }

    [Fact]
    public async Task A_second_box_with_the_same_name_gets_a_counted_locator()
    {
        await using var adapter = await StartedAsync(new FakeScreen(), new FakeDetector(new DetectedElement("Button", "Close", new ScreenRect(20, 20, 40, 40))));
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));

        var element = (await adapter.LocateAsync("the other close button", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();

        element.Id.ShouldBe(2);
        element.Locator.ShouldBe("vision:Button:Close#2");
        element.Occurrence.ShouldBe(2);
    }

    [Fact]
    public async Task On_a_retina_mac_a_located_box_is_clicked_at_the_right_point()
    {
        var screen = new FakeScreen(scale: 2);
        await using var adapter = await StartedAsync(screen);
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(600, 20, 40, 40)), ""));

        var element = (await adapter.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();
        await adapter.ClickAsync(ActionTarget.Element(element.Id), ClickKind.Left, Ct);

        // The window is at (200, 400) in pixels. MacScreen turns the pixels (620, 40) into the points (310, 20) itself.
        element.Bounds.ShouldBe(new ScreenRect(800, 420, 40, 40));
        screen.Clicks.ShouldBe([(620, 40)]);
    }

    [Fact]
    public async Task The_same_question_on_an_unchanged_picture_doesnt_ask_again()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(first);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));
        var found = await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        var again = await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);
        await using var second = await StartedAsync(new FakeScreen(), cache: cache);
        var state = await ReadAsync(second);
        var fromSecond = await second.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        _locator.Questions.Count.ShouldBe(1);
        again.Element.ShouldBe(found.Element);
        fromSecond.Element.ShouldBe(found.Element);
        state.Elements.ShouldContain(found.Element!);
        _detector.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task A_different_hint_asks_again_on_the_same_picture()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new NotThere("No"));
        _locator.Answers.Enqueue(new NotThere("No"));
        _locator.Answers.Enqueue(new NotThere("No"));

        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, Ct);
        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, new LocateHint("VERA will click it."), Ct);
        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, new LocateHint("Look again."), Ct);

        _locator.Questions.Select(q => q.Hint?.Advice).ShouldBe([null, "VERA will click it.", "Look again."]);
    }

    [Fact]
    public async Task What_the_step_is_for_asks_again_too()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        var hint = new LocateHint("VERA will type text into it.") { Typing = "cats", Next = "press enter" };
        LocateHint[] hints = [hint, hint with { Typing = "dogs" }, hint with { Next = "press tab" }, hint with { Careful = true }];
        foreach (var each in hints)
        {
            _locator.Answers.Enqueue(new NotThere("No"));
            await adapter.LocateAsync("Save", LocateCare.Act, wantsField: true, each, Ct);
        }

        _locator.Questions.Select(q => q.Hint).ShouldBe(hints);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_model_compared_comes_with_the_element(bool found)
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        var compared = new ComparedPlaces([new PlaceOption("the menu", "open the menu")], 0, Sure: false);
        _locator.Answers.Enqueue(found
            ? new Boxed(new DetectedElement("Button", "Menu", new ScreenRect(10, 10, 40, 40)), "r") { Compared = compared }
            : new NotThere("No") { Compared = compared });

        (await adapter.LocateAsync("the menu", LocateCare.Act, wantsField: false, new LocateHint("VERA will click it."), Ct)).Compared.ShouldBe(compared);
    }

    [Fact]
    public async Task The_same_hint_is_answered_from_before()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new NotThere("No"));
        var hint = new LocateHint("VERA will click it.", "Save the note");

        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, hint, Ct);
        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, hint, Ct);

        _locator.Questions.ShouldHaveSingleItem().Hint.ShouldBe(hint);
    }

    [Fact]
    public async Task Another_care_or_a_field_is_asked_again()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new NotThere("No"));
        _locator.Answers.Enqueue(new NotThere("No"));
        _locator.Answers.Enqueue(new NotThere("No"));

        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, Ct);
        await adapter.LocateAsync("Save", LocateCare.MustMatch, wantsField: false, Ct);
        await adapter.LocateAsync("Save", LocateCare.Act, wantsField: true, Ct);

        _locator.Questions.Count.ShouldBe(3);
    }

    [Fact]
    public async Task Not_there_on_an_unchanged_picture_doesnt_ask_again()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(first);
        _locator.Answers.Enqueue(new NotThere("There is no spinner"));
        var notThere = await first.LocateAsync("the spinner", LocateCare.MustBeGone, wantsField: false, Ct);

        // A wait reads the window again and again: the same picture is the same answer, from this adapter or the next one.
        await ReadAsync(first);
        var again = await first.LocateAsync("the spinner", LocateCare.MustBeGone, wantsField: false, Ct);
        await using var second = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(second);
        var fromSecond = await second.LocateAsync("the spinner", LocateCare.MustBeGone, wantsField: false, Ct);

        _locator.Questions.Count.ShouldBe(1);
        notThere.ShouldBe(new LocateResult(null, "There is no spinner", false));
        again.ShouldBe(notThere);
        fromSecond.ShouldBe(notThere);
    }

    [Fact]
    public async Task Not_there_is_asked_again_after_the_picture_changed()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(first);
        _locator.Answers.Enqueue(new NotThere("Not yet"));
        await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        await using var second = await StartedAsync(new FakeScreen(SKColors.Black), cache: cache);
        await ReadAsync(second);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));
        var result = await second.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        // The first adapter still holds the old picture: the answer about the new one isn't given for it.
        _locator.Answers.Enqueue(new NotThere("Still not on the old picture"));
        var onOld = await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        _locator.Questions.Count.ShouldBe(3);
        result.Element.ShouldNotBeNull().Name.ShouldBe("Close");
        onOld.Element.ShouldBeNull();
    }

    // A small icon that appears keeps the window "almost the same", so its reading is reused; a "not there" about the old picture must not be.
    [Fact]
    public async Task Not_there_is_asked_again_when_a_small_part_of_the_picture_changed()
    {
        var cache = new VisionReadingCache();
        var screen = new FakeScreen();
        await using var adapter = await StartedAsync(screen, cache: cache);
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new NotThere("There is no badge"));
        await adapter.LocateAsync("the red badge", LocateCare.MustMatch, wantsField: false, Ct);

        screen.Square = new SKRectI(300, 100, 312, 112);
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Image", "Badge", new ScreenRect(300, 100, 12, 12)), "The red dot"));
        var result = await adapter.LocateAsync("the red badge", LocateCare.MustMatch, wantsField: false, Ct);

        _detector.Calls.ShouldBe(2);
        _locator.Questions.Count.ShouldBe(2);
        result.Element.ShouldNotBeNull().Name.ShouldBe("Badge");
    }

    // "Total: 41" becoming "Total: 42" changes a few pixels only: read with OCR, the lines always come from the picture as it is now.
    [Fact]
    public async Task Lines_read_with_ocr_come_from_the_current_picture_even_when_it_almost_didnt_change()
    {
        var screen = new FakeScreen();
        var totals = new FakeDetector(new IReadOnlyList<DetectedElement>[]
        {
            [new DetectedElement(VisionRoles.ReadText, "Total: 41", new ScreenRect(20, 20, 100, 20))],
            [new DetectedElement(VisionRoles.ReadText, "Total: 42", new ScreenRect(20, 20, 100, 20))],
        });
        await using var adapter = await StartedAsync(screen, totals);
        await ReadAsync(adapter);

        screen.Square = new SKRectI(110, 25, 116, 35);
        var state = await ReadAsync(adapter);

        state.Elements.Single(e => e.Id == 1).Value.ShouldBe("Total: 42");
    }

    // An icon that went away changes a few pixels only: what the model found on the old picture isn't given for the new one.
    [Fact]
    public async Task A_found_answer_is_not_reused_on_a_picture_that_almost_didnt_change()
    {
        var screen = new FakeScreen { Square = new SKRectI(300, 100, 312, 112) };
        await using var adapter = await StartedAsync(screen);
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Image", "Badge", new ScreenRect(300, 100, 12, 12)), "The red dot"));
        (await adapter.LocateAsync("the red badge", LocateCare.MustMatch, wantsField: false, Ct)).Element.ShouldNotBeNull();

        screen.Square = null;
        var state = await ReadAsync(adapter);
        _locator.Answers.Enqueue(new NotThere("No badge"));
        var again = await adapter.LocateAsync("the red badge", LocateCare.MustMatch, wantsField: false, Ct);

        _locator.Questions.Count.ShouldBe(2);
        again.Element.ShouldBeNull();
        state.Elements.ShouldNotContain(e => e.Name == "Badge");
    }

    // OCR couldn't run and the model listed the elements: asking it again for a caret that blinked would be slow, so the reading is reused as before.
    [Fact]
    public async Task A_reading_the_model_listed_is_reused_on_a_picture_that_almost_didnt_change()
    {
        var screen = new FakeScreen();
        var listed = new FakeDetector(new ModelListedElements([new DetectedElement("Button", "OK", new ScreenRect(10, 10, 40, 20))]));
        await using var adapter = await StartedAsync(screen, listed);
        await ReadAsync(adapter);

        screen.Square = new SKRectI(300, 100, 302, 112);
        await ReadAsync(adapter);

        listed.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Two_adapters_on_the_same_reading_never_give_two_boxes_one_number()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), cache: cache);
        await using var second = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(first);
        await ReadAsync(second);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Menu", new ScreenRect(10, 10, 20, 20)), ""));

        var close = (await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();
        var menu = (await second.LocateAsync("the menu icon", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();

        menu.Id.ShouldNotBe(close.Id);
        second.Latest.ShouldNotBeNull().Elements.Select(e => e.Id).ShouldBeUnique();
        second.Latest!.Elements.ShouldContain(close);
        await using var third = await StartedAsync(new FakeScreen(), cache: cache);
        var state = await ReadAsync(third);
        state.Elements.Select(e => e.Id).ShouldBeUnique();
        state.Elements.ShouldContain(close);
        state.Elements.ShouldContain(menu);
        _detector.Calls.ShouldBe(1);
    }

    // Another adapter on the same reading already asked: its box is the answer, without the model, and isn't added a second time.
    [Fact]
    public async Task A_box_another_adapter_found_on_the_same_reading_is_reused()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), cache: cache);
        await using var second = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(first);
        await ReadAsync(second);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));
        var close = (await second.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();

        var again = await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        again.Element.ShouldBe(close);
        _locator.Questions.Count.ShouldBe(1);
        first.Latest.ShouldNotBeNull().Elements.Count(e => e.Name == "Close").ShouldBe(1);
        await first.ClickAsync(ActionTarget.Element(close.Id), ClickKind.Left, Ct);
        await using var third = await StartedAsync(new FakeScreen(), cache: cache);
        (await ReadAsync(third)).Elements.Count(e => e.Name == "Close").ShouldBe(1);
    }

    // A part of a line and a box put back are only in the adapter that made them: the cache never gives their numbers to another adapter's box.
    [Fact]
    public async Task A_box_another_adapter_draws_never_takes_the_number_of_a_part_or_a_box_put_back()
    {
        var cache = new VisionReadingCache();
        IReadOnlyList<TextPiece> words = [new(0, 4, new ScreenRect(20, 20, 30, 16)), new(5, 4, new ScreenRect(60, 20, 30, 16))];
        var menu = new FakeDetector(new DetectedElement(VisionRoles.ReadText, "File Edit", new ScreenRect(20, 20, 70, 16), words));
        await using var first = await StartedAsync(new FakeScreen(), menu, cache);
        await using var second = await StartedAsync(new FakeScreen(), menu, cache);
        var line = (await ReadAsync(first)).Elements.Single(e => e.Id == 1);
        await ReadAsync(second);
        var file = first.Narrow(line, "File").ShouldNotBeNull();
        first.Remember(new UiElement(0, "Button", "Close", new ScreenRect(400, 210, 20, 20), true, "vision:Button:Close", Source: ElementSource.Vision), 400, 300).ShouldBeTrue();
        var putBack = first.Latest.ShouldNotBeNull().Elements[^1];
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Menu", new ScreenRect(10, 10, 20, 20)), ""));
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Help", new ScreenRect(40, 10, 20, 20)), ""));

        var drawn = (await second.LocateAsync("the menu icon", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();
        var help = (await first.LocateAsync("the help icon", LocateCare.Act, wantsField: false, Ct)).Element.ShouldNotBeNull();

        drawn.Id.ShouldNotBe(file.Id);
        drawn.Id.ShouldNotBe(putBack.Id);
        first.Latest.ShouldNotBeNull().Elements.Select(e => e.Id).ShouldBeUnique();
        first.Latest!.Elements.ShouldContain(drawn);
        first.Latest.Elements.ShouldContain(help);
    }

    [Fact]
    public async Task A_line_of_text_carries_its_text_as_its_value()
    {
        await using var adapter = await StartedAsync(new FakeScreen());

        var state = await ReadAsync(adapter);

        state.Elements.Single(e => e.Name == "Save").Value.ShouldBe("Save");
        state.Elements[0].Value.ShouldBeNull();
    }

    [Fact]
    public async Task A_window_the_model_listed_nothing_for_is_read_again()
    {
        // OCR couldn't run and the model, asked instead, found nothing: that is a failed reading, not a window without text.
        var listed = new FakeDetector(new ModelListedElements([]));
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), listed, cache);
        await ReadAsync(first);
        await using var second = await StartedAsync(new FakeScreen(), listed, cache);
        await ReadAsync(second);

        listed.Calls.ShouldBe(2);
    }

    // The chat lists everything on a window read with OCR with the model, so it must know which reading it has, also after a box was found or reused.
    [Fact]
    public async Task The_adapter_tells_whether_a_model_listed_the_reading()
    {
        var cache = new VisionReadingCache();
        await using var ocr = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(ocr);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));
        await ocr.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);
        await using var again = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(again);

        var listed = new FakeDetector(new ModelListedElements([new DetectedElement("Button", "OK", new ScreenRect(10, 10, 40, 20))]));
        await using var fellBack = await StartedAsync(new FakeScreen(SKColors.Black), listed, cache);
        await ReadAsync(fellBack);
        await using var reused = await StartedAsync(new FakeScreen(SKColors.Black), listed, cache);
        await ReadAsync(reused);

        ocr.ListedByModel.ShouldBeFalse();
        again.ListedByModel.ShouldBeFalse();
        fellBack.ListedByModel.ShouldBeTrue();
        reused.ListedByModel.ShouldBeTrue();
        listed.Calls.ShouldBe(1);
    }

    // Two adapters may read the same window at once: what a reading from the cache is (its word places, whether it was read with OCR)
    // comes with it in one look, not in a second one that may already see the other adapter's reading.
    [Fact]
    public void A_reading_from_the_cache_comes_with_its_word_places_and_kind()
    {
        var cache = new VisionReadingCache();
        var bounds = new ScreenRect(0, 0, 400, 300);
        byte[] png = [1, 2, 3];
        var words = new Dictionary<int, IReadOnlyList<TextPiece>> { [1] = [new TextPiece(0, 4, new ScreenRect(10, 10, 30, 14))] };
        var put = cache.Put(1, bounds, png, [new UiElement(1, "ReadText", "File Edit", new ScreenRect(10, 10, 80, 14), true, "a")], words, exact: true);

        cache.TryGet(1, bounds, png, 0.01, out var elements, out var reading, out var kept, out var exact).ShouldBeTrue();
        cache.Put(1, bounds, new byte[] { 4, 5, 6 }, [], null, exact: false);

        (reading, exact, elements.Count).ShouldBe((put, true, 1));
        kept.ShouldBeSameAs(words);
    }

    [Fact]
    public async Task A_window_the_model_listed_elements_for_is_reused()
    {
        var listed = new FakeDetector(new ModelListedElements([new DetectedElement("Button", "OK", new ScreenRect(10, 10, 40, 20))]));
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), listed, cache);
        await ReadAsync(first);
        await using var second = await StartedAsync(new FakeScreen(), listed, cache);
        await ReadAsync(second);

        listed.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task A_changed_picture_asks_again()
    {
        var cache = new VisionReadingCache();
        await using var first = await StartedAsync(new FakeScreen(), cache: cache);
        await ReadAsync(first);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Close", new ScreenRect(300, 10, 20, 20)), ""));
        await first.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        await using var second = await StartedAsync(new FakeScreen(SKColors.Black), cache: cache);
        var state = await ReadAsync(second);
        _locator.Answers.Enqueue(new NotThere("Gone"));
        var result = await second.LocateAsync("the close button", LocateCare.Act, wantsField: false, Ct);

        _locator.Questions.Count.ShouldBe(2);
        result.Element.ShouldBeNull();
        state.Elements.ShouldNotContain(e => e.Name == "Close");
    }

    [Fact]
    public async Task A_window_with_no_text_still_asks_the_locator()
    {
        var empty = new FakeDetector();
        var cache = new VisionReadingCache();
        await using var adapter = await StartedAsync(new FakeScreen(), empty, cache);
        var state = await ReadAsync(adapter);
        _locator.Answers.Enqueue(new Boxed(new DetectedElement("Button", "Settings", new ScreenRect(10, 10, 30, 30)), "The gear"));

        var result = await adapter.LocateAsync("the settings icon", LocateCare.Act, wantsField: false, Ct);

        state.Elements.ShouldHaveSingleItem().Id.ShouldBe(0);
        _locator.Questions.ShouldHaveSingleItem().Candidates.ShouldBeEmpty();
        result.Element.ShouldNotBeNull().Id.ShouldBe(1);

        // Reading nothing is a valid reading here: the next adapter reuses it instead of reading again.
        await using var second = await StartedAsync(new FakeScreen(), empty, cache);
        await ReadAsync(second);
        empty.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task Not_there_and_gave_up_are_told_apart()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        _locator.Answers.Enqueue(new GaveUp("The window is still loading"));
        _locator.Answers.Enqueue(new NotThere("There is no Delete button"));

        var gaveUp = await adapter.LocateAsync("Delete", LocateCare.Act, wantsField: false, Ct);

        // Giving up is never kept: the same question is asked again.
        var notThere = await adapter.LocateAsync("Delete", LocateCare.Act, wantsField: false, Ct);

        gaveUp.ShouldBe(new LocateResult(null, "The window is still loading", true));
        notThere.ShouldBe(new LocateResult(null, "There is no Delete button", false));
        _locator.Questions.Count.ShouldBe(2);
    }

    [Fact]
    public async Task Remember_adds_a_box_only_when_the_window_has_the_same_size()
    {
        var screen = new FakeScreen();
        await using var adapter = await StartedAsync(screen);
        await ReadAsync(adapter);
        var known = new UiElement(9, "Button", "Close", new ScreenRect(400, 210, 20, 20), true, "vision:Button:Close", Source: ElementSource.Vision);

        adapter.Remember(known, 500, 300).ShouldBeFalse();
        adapter.Latest.ShouldNotBeNull().Elements.Count.ShouldBe(3);

        adapter.Remember(known, 400, 300).ShouldBeTrue();
        var added = adapter.Latest.ShouldNotBeNull().Elements[^1];
        added.ShouldBe(known with { Id = 3 });

        await adapter.ClickAsync(ActionTarget.Element(3), ClickKind.Left, Ct);
        screen.Clicks.ShouldBe([(310, 20)]);
        _locator.Questions.ShouldBeEmpty();
    }

    [Fact]
    public async Task Without_a_locator_locate_is_not_supported()
    {
        var adapter = new ScreenAdapter(new FakeScreen(), _detector, null, new VisionReadingCache(), 2.0, _geometry, _time);
        await using var _ = adapter;
        await adapter.StartAsync(new AppTarget("Demo", AppPlatform.Screen, "", ProcessId: 1), Ct);
        await ReadAsync(adapter);

        adapter.CanLocate.ShouldBeFalse();
        await Should.ThrowAsync<NotSupportedException>(() => adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, Ct));
    }

    [Fact]
    public async Task With_a_locator_locate_is_supported()
    {
        await using var adapter = await StartedAsync(new FakeScreen());

        adapter.CanLocate.ShouldBeTrue();
    }

    [Fact]
    public async Task Locating_needs_a_reading()
    {
        await using var adapter = await StartedAsync(new FakeScreen());

        var error = await Should.ThrowAsync<InvalidOperationException>(() => adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, Ct));

        error.Message.ShouldBe("Read the screen first.");
        adapter.Latest.ShouldBeNull();
    }

    [Fact]
    public async Task A_model_that_never_answers_stops_the_lookup_after_the_time_limit()
    {
        await using var adapter = await StartedAsync(new FakeScreen());
        await ReadAsync(adapter);
        _locator.Silent = true;

        var error = await Should.ThrowAsync<InvalidOperationException>(() => RunOnTheClock(adapter.LocateAsync("Save", LocateCare.Act, wantsField: false, Ct)));

        error.Message.ShouldBe("The model took longer than 90 s to find \"Save\". Try again, or pick a faster model in Settings.");
    }

    private async Task<ScreenAdapter> StartedAsync(IScreen screen, IElementDetector? detector = null, VisionReadingCache? cache = null)
    {
        var adapter = new ScreenAdapter(screen, detector ?? _detector, _locator, cache ?? new VisionReadingCache(), 2.0, _geometry, _time);
        await adapter.StartAsync(new AppTarget("Demo", AppPlatform.Screen, "", ProcessId: 1), Ct);
        return adapter;
    }

    private Task<ScreenState> ReadAsync(ScreenAdapter adapter) => RunOnTheClock(adapter.GetScreenStateAsync(Ct));

    // The settle waits and the time limit run on the fake clock, so the clock is moved on until the task is done.
    private async Task<T> RunOnTheClock<T>(Task<T> task)
    {
        while (!task.IsCompleted)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, Ct);
        }

        return await task;
    }

    // Gives each reading in turn, the last one from then on.
    private sealed class FakeDetector(IReadOnlyList<DetectedElement>[] readings) : IElementDetector
    {
        public FakeDetector(params DetectedElement[] elements)
            : this((IReadOnlyList<DetectedElement>)elements)
        {
        }

        public FakeDetector(IReadOnlyList<DetectedElement> elements)
            : this([elements])
        {
        }

        public int Calls { get; private set; }

        public Task<IReadOnlyList<DetectedElement>> DetectAsync(ReadOnlyMemory<byte> screenshotPng, string windowTitle, CancellationToken ct) =>
            Task.FromResult(readings[Math.Min(Calls++, readings.Length - 1)]);
    }

    private sealed class FakeLocator : IElementLocator
    {
        public Queue<LocateAnswer> Answers { get; } = [];

        public List<LocateQuestion> Questions { get; } = [];

        public bool Silent { get; set; }

        public async Task<LocateAnswer> LocateAsync(LocateQuestion question, CancellationToken ct)
        {
            Questions.Add(question);
            if (Silent)
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            return Answers.Dequeue();
        }
    }

    private sealed class FakeGeometry : IWindowGeometry
    {
        public nint Find(AppTarget target) => 7;

        public ScreenRect? VisibleBounds(nint window) => WindowPoints;

        public bool IsMinimized(nint window) => false;

        public Task<bool> BringToFrontAsync(nint window, CancellationToken ct) => Task.FromResult(false);

        public string Title(nint window) => "Demo";

        public void Release(nint window)
        {
        }
    }

    /// <summary>A screen with <paramref name="scale"/> pixels per point (2 on a Retina Mac), showing one colour. Records clicks in the screenshot's pixels.</summary>
    private sealed class FakeScreen(SKColor? colour = null, int scale = 1) : IScreen
    {
        private long _sequence;

        public List<(int X, int Y)> Clicks { get; } = [];

        /// <summary>A small black square drawn on the window, in the screenshot's pixels; none when null.</summary>
        public SKRectI? Square { get; set; }

        public Task<ScreenFrame> ScreenshotAsync(double? scale = null, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<ScreenFrame> ScreenshotAreaAsync(int left, int top, int width, int height, CancellationToken ct = default)
        {
            using var bitmap = new SKBitmap(width * scale, height * scale);
            bitmap.Erase(colour ?? SKColors.White);
            if (Square is { } square)
            {
                using var canvas = new SKCanvas(bitmap);
                using var paint = new SKPaint { Color = SKColors.Black };
                canvas.DrawRect(square, paint);
            }

            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return Task.FromResult(new ScreenFrame(width * scale, height * scale, scale, width * scale, height * scale, data.ToArray(), DateTimeOffset.UnixEpoch, ++_sequence));
        }

        public Task ClickAsync(int x, int y, MouseButton button = MouseButton.Left, int clicks = 1, CancellationToken ct = default)
        {
            Clicks.Add((x, y));
            return Task.CompletedTask;
        }

        public Task MoveAsync(int x, int y, CancellationToken ct = default) => Task.CompletedTask;

        public Task ScrollAsync(int x, int y, int deltaY, int deltaX = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task DragAsync(int fromX, int fromY, int toX, int toY, MouseButton button = MouseButton.Left, CancellationToken ct = default) => Task.CompletedTask;

        public Task TypeTextAsync(string text, TypeTextOptions? options = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task KeyAsync(string combo, int repeat = 1, CancellationToken ct = default) => Task.CompletedTask;
    }
}
