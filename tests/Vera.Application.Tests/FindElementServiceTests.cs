using SkiaSharp;

using Vera.Core;
using Vera.Knowledge;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class FindElementServiceTests : IDisposable
{
    private static readonly UiElement Window = new(0, "Window", "App", new ScreenRect(100, 100, 200, 100), true, "window");
    private static readonly UiElement LogIn = new(7, "Button", "Log in", new ScreenRect(120, 120, 80, 30), true, "login");

    private readonly string _output = Path.Combine(Path.GetTempPath(), "vera-find-tests", Guid.NewGuid().ToString("N"));
    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly ILlmClient _llm = Substitute.For<ILlmClient>();

    public FindElementServiceTests()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, LogIn));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_click_answer_is_found_and_saved()
    {
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));

        var result = await NewService().FindAsync(1234, "App", "Log in button", Ct);

        result.Found.ShouldBeTrue();
        result.Element.ShouldNotBeNull().Id.ShouldBe(7);
        File.Exists(result.ImagePath).ShouldBeTrue();
    }

    [Fact]
    public async Task Plain_text_can_be_found()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Item added to cart", new ScreenRect(10, 70, 120, 14), 0.9)]);

        // After the window (0) and Log in (7), the text is element 8.
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(8), null, "The message"));
        var result = await NewService(reader).FindAsync(1234, "App", "cart message", Ct);

        result.Found.ShouldBeTrue();
        result.Element.ShouldNotBeNull().Name.ShouldBe("Item added to cart");
        TextLines.Is(result.Element).ShouldBeTrue();
    }

    // #31: the tester took Find's picture for what the model saw; for a model elsewhere it is covered the same way.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_saved_picture_is_covered_only_for_a_model_elsewhere(bool hosted)
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Write to ana@example.com", new ScreenRect(10, 70, 120, 14), 0.9)]);
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));

        var service = new FindElementService(_ => _adapter, _llm, _output, textReader: reader, hideWords: hosted ? [] : null);
        var result = await service.FindAsync(1234, "App", "Log in button", Ct);

        using var saved = SKBitmap.Decode(result.ImagePath);
        saved.GetPixel(60, 69).ShouldBe(hosted ? SKColors.Black : SKColors.White);
    }

    // The picture is read once more as it is about to be saved and sent: what the first covering missed is covered too (#31).
    [Fact]
    public async Task Finds_picture_is_checked_before_it_is_saved()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(
            [new ScreenText("Item added to cart", new ScreenRect(10, 70, 120, 14), 0.9)],
            [new ScreenText("Write to ana@example.com", new ScreenRect(10, 40, 150, 14), 0.9)]);
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));

        var result = await new FindElementService(_ => _adapter, _llm, _output, textReader: reader, hideWords: []).FindAsync(1234, "App", "Log in button", Ct);

        using var saved = SKBitmap.Decode(result.ImagePath);
        saved.GetPixel(60, 47).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task A_face_is_covered_on_the_saved_picture()
    {
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<ScreenText>());
        var finder = Substitute.For<IPictureFinder>();
        finder.FindAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new FoundPicture(PictureKind.Face, new ScreenRect(10, 40, 60, 30))]);
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));

        var result = await new FindElementService(_ => _adapter, _llm, _output, textReader: reader, hideWords: [], pictures: finder).FindAsync(1234, "App", "Log in button", Ct);

        using var saved = SKBitmap.Decode(result.ImagePath);
        saved.GetPixel(40, 42).ShouldBe(SKColors.Black);
    }

    [Fact]
    public async Task Found_text_is_not_clicked()
    {
        var text = new UiElement(2, TextLines.Role, "Item added to cart", new ScreenRect(110, 170, 120, 14), true, "Text:Item added to cart", "Item added to cart", ElementSource.Vision);

        var error = await Should.ThrowAsync<InvalidOperationException>(() => NewService().ClickAsync(1234, "App", text, Ct));

        error.Message.ShouldBe("text \"Item added to cart\" is text VERA read on the screen, not a button or field, so VERA can't click it yet.");
        await _adapter.DidNotReceive().ClickAsync(Arg.Any<ActionTarget>(), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Two_finds_in_the_same_second_keep_both_screenshots()
    {
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));

        var first = await NewService().FindAsync(1234, "App", "Log in button", Ct);
        var second = await NewService().FindAsync(1234, "App", "Log in button", Ct);

        second.ImagePath.ShouldNotBe(first.ImagePath);
        File.Exists(first.ImagePath).ShouldBeTrue();
        File.Exists(second.ImagePath).ShouldBeTrue();
    }

    // #58: VERA's window comes back right after the reading, before the model is asked, and again after an action.
    [Fact]
    public async Task VERAs_window_comes_back_after_reading_and_after_acting()
    {
        var window = new FrontWindow(77);
        var front = Substitute.For<IFrontWindow>();
        front.Current().Returns(window);
        var order = new List<string>();
        front.BringBackAsync(window, Arg.Any<CancellationToken>()).Returns(_ => { order.Add("front"); return true; });
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>())
            .Returns(_ => { order.Add("model"); return new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, ""); });
        var service = new FindElementService(_ => _adapter, _llm, _output, front);

        var found = await service.FindAsync(1234, "App", "Log in button", Ct);
        await service.ClickAsync(1234, "App", found.Element!, Ct);

        order.ShouldBe(["front", "model", "front"]);
    }

    [Fact]
    public async Task A_secret_typed_by_a_run_is_hidden_from_the_model()
    {
        var trail = new SecretTrail();
        trail.Typed(1234, LogIn, ["s3cret"]);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, LogIn with { Name = "Log in as s3cret" }));
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));

        var result = await new FindElementService(_ => _adapter, _llm, _output, trail: trail).FindAsync(1234, "App", "Log in button", Ct);

        result.Element.ShouldNotBeNull().Name.ShouldBe("Log in as ***");
        await _llm.Received(1).DecideNextActionAsync(
            Arg.Any<TestTask>(), Arg.Is<ScreenState>(s => s.Elements.All(e => !e.Name.Contains("s3cret"))), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_give_up_answer_is_not_found_and_says_why()
    {
        ModelAnswers(new AgentAction(AgentActionType.GiveUp, null, null, "The page is blank"));

        var result = await NewService().FindAsync(1234, "App", "Log in button", Ct);

        result.Found.ShouldBeFalse();
        result.Reason.ShouldBe("The AI gave up: The page is blank");
    }

    [Fact]
    public async Task A_fail_answer_is_not_found_with_the_models_reason()
    {
        ModelAnswers(new AgentAction(AgentActionType.Fail, null, null, "No such button"));

        var result = await NewService().FindAsync(1234, "App", "Log in button", Ct);

        result.Found.ShouldBeFalse();
        result.Element.ShouldBeNull();
        result.Reason.ShouldBe("No such button");
        File.Exists(result.ImagePath).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Log in", true)]
    [InlineData("Cancel", false)]
    public async Task It_says_when_another_element_has_the_same_name(string otherName, bool expected)
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, LogIn, LogIn with { Id = 8, Name = otherName }));
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, ""));

        var result = await NewService().FindAsync(1234, "App", "Log in button", Ct);

        result.SameNameElsewhere.ShouldBe(expected);
    }

    [Theory]
    [InlineData("Delete file", true)]
    [InlineData("Log in", false)]
    public void Risky_names_are_recognised(string name, bool expected)
    {
        FindElementService.IsRisky(LogIn with { Name = name }).ShouldBe(expected);
    }

    [Fact]
    public async Task The_app_is_attached_by_process_id()
    {
        ModelAnswers(new AgentAction(AgentActionType.Fail, null, null, ""));

        await NewService().FindAsync(1234, "App", "Log in button", Ct);

        await _adapter.Received(1).StartAsync(Arg.Is<AppTarget>(t => t.ProcessId == 1234 && t.Platform == AppPlatform.Desktop), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Finding_and_clicking_use_the_picked_window()
    {
        ModelAnswers(new AgentAction(AgentActionType.Fail, null, null, ""));
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, LogIn));
        var service = NewService();

        await service.FindAsync(1234, "App", "Log in button", Ct, window: 77);
        await service.ClickAsync(1234, "App", LogIn, Ct, window: 77);

        await _adapter.Received(2).StartAsync(Arg.Is<AppTarget>(t => t.Window == 77), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_model_is_asked_to_click_what_the_tester_typed()
    {
        ModelAnswers(new AgentAction(AgentActionType.Fail, null, null, ""));

        await NewService().FindAsync(1234, "App", "Log in button", Ct);

        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.Description == "Click the Log in button"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_expected_result_is_a_click_so_seeing_the_element_is_not_already_done()
    {
        ModelAnswers(new AgentAction(AgentActionType.Fail, null, null, ""));

        await NewService().FindAsync(1234, "App", "Log in button", Ct);

        await _llm.Received(1).DecideNextActionAsync(
            Arg.Is<TestTask>(t => t.ExpectedResult == "The Log in button has been clicked"), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_window_without_elements_is_not_found_without_asking_the_model()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window));

        var result = await NewService().FindAsync(1234, "App", "Log in button", Ct);

        result.Found.ShouldBeFalse();
        result.Reason.ShouldBe("VERA can't see any buttons or fields in this window. Is it minimized?");
        await _llm.DidNotReceiveWithAnyArgs().DecideNextActionAsync(default!, default!, default!, Ct);
    }

    [Fact]
    public async Task A_closed_app_throws_and_saves_nothing()
    {
        _adapter.StartAsync(Arg.Any<AppTarget>(), Arg.Any<CancellationToken>()).Returns(Task.FromException(new InvalidOperationException("The app is closed or has no window.")));

        await Should.ThrowAsync<InvalidOperationException>(() => NewService().FindAsync(1234, "App", "Log in button", Ct));

        Directory.Exists(_output).ShouldBeFalse();
    }

    [Fact]
    public async Task Clicking_reads_the_window_again_and_clicks_the_same_element_by_its_new_id()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, LogIn with { Id = 3 }));

        var clicked = await NewService().ClickAsync(1234, "App", LogIn, Ct);

        clicked.Id.ShouldBe(3);
        await _adapter.Received(1).StartAsync(Arg.Is<AppTarget>(t => t.ProcessId == 1234), Arg.Any<CancellationToken>());
        await _adapter.Received(1).ClickAsync(ActionTarget.Element(3), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_the_same_element_appears_twice_the_one_nearest_its_old_place_is_clicked()
    {
        var far = LogIn with { Id = 3, Bounds = new ScreenRect(400, 400, 80, 30) };
        var near = LogIn with { Id = 4, Bounds = new ScreenRect(125, 120, 80, 30) };
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, far, near));

        await NewService().ClickAsync(1234, "App", LogIn, Ct);

        await _adapter.Received(1).ClickAsync(ActionTarget.Element(4), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_element_with_another_name_role_or_locator_is_not_the_same()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(
            Window, LogIn with { Name = "Log out" }, LogIn with { Role = "Link" }, LogIn with { Locator = "other" }));

        var error = await Should.ThrowAsync<InvalidOperationException>(() => NewService().ClickAsync(1234, "App", LogIn, Ct));

        error.Message.ShouldBe("\"Log in\" is no longer on the screen.");
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Clicking_does_not_ask_the_model()
    {
        await NewService().ClickAsync(1234, "App", LogIn, Ct);

        await _llm.DidNotReceiveWithAnyArgs().DecideNextActionAsync(default!, default!, default!, Ct);
    }

    [Fact]
    public async Task A_click_the_app_refuses_passes_its_message_on()
    {
        _adapter.ClickAsync(Arg.Any<ActionTarget>(), Arg.Any<ClickKind>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("The app's window is minimized. Restore it and try again.")));

        var error = await Should.ThrowAsync<InvalidOperationException>(() => NewService().ClickAsync(1234, "App", LogIn, Ct));

        error.Message.ShouldBe("The app's window is minimized. Restore it and try again.");
    }

    private static readonly UiElement Email = new(8, "Edit", "Email", new ScreenRect(120, 160, 120, 20), true, "email");

    [Fact]
    public async Task Typing_reads_the_window_again_and_types_into_the_same_field_by_its_new_id()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, LogIn, Email with { Id = 5 }));

        var typed = await NewService().TypeAsync(1234, "App", Email, "ana@example.com", Ct);

        typed.Id.ShouldBe(5);
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(5), "ana@example.com", Arg.Any<CancellationToken>());
        await _adapter.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    [Fact]
    public async Task Typing_into_a_field_that_is_gone_throws_and_types_nothing()
    {
        var error = await Should.ThrowAsync<InvalidOperationException>(() => NewService().TypeAsync(1234, "App", Email, "x", Ct));

        error.Message.ShouldBe("\"Email\" is no longer on the screen.");
        await _adapter.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    [Fact]
    public void Only_text_fields_areas_and_combos_accept_text()
    {
        FindElementService.AcceptsText(Email).ShouldBeTrue();
        FindElementService.AcceptsText(Email with { Role = "Document" }).ShouldBeTrue();
        FindElementService.AcceptsText(Email with { Role = "ComboBox" }).ShouldBeTrue();
        FindElementService.AcceptsText(LogIn).ShouldBeFalse();
        FindElementService.AcceptsText(LogIn with { Role = "TabItem" }).ShouldBeFalse();
    }

    public void Dispose()
    {
        if (Directory.Exists(_output))
        {
            Directory.Delete(_output, recursive: true);
        }
    }

    [Fact]
    public async Task Find_in_vision_mode_reads_with_a_vision_target()
    {
        AppTarget? seen = null;
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(7), null, "It says Log in"));
        var service = new FindElementService(t => { seen = t; return _adapter; }, _llm, _output, mode: InteractionMode.Vision);

        await service.FindAsync(1234, "App", "Log in button", Ct);

        seen.ShouldNotBeNull().Mode.ShouldBe(InteractionMode.Vision);
    }

    [Fact]
    public async Task Find_in_pure_vision_boxes_the_located_element()
    {
        // Read with OCR, the window has one line; the locator draws a box for the icon and adds it to its reading.
        var line = new UiElement(1, VisionRoles.ReadText, "Welcome", new ScreenRect(110, 110, 80, 14), true, "ReadText:Welcome", null, ElementSource.Vision);
        var gear = new UiElement(2, "Button", "Settings", new ScreenRect(250, 160, 20, 20), true, "Button:Settings", null, ElementSource.Vision);
        var read = Screen(Window, line);
        var latest = read;
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(read);
        locating.Latest.Returns(_ => latest);
        bool? disposedWhenLocating = null;
        locating.LocateAsync("settings icon", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            disposedWhenLocating = locating.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IAsyncDisposable.DisposeAsync));
            latest = read with { Elements = [Window, line, gear] };
            return new LocateResult(gear, "The gear", false);
        });

        var result = await new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision).FindAsync(1234, "App", "settings icon", Ct);

        result.Found.ShouldBeTrue();
        result.Element.ShouldBe(gear);
        result.Reason.ShouldBe("The gear");
        await _llm.DidNotReceiveWithAnyArgs().DecideNextActionAsync(default!, default!, default!, Ct);

        // The adapter is kept until the element is found: the box lives in its reading.
        disposedWhenLocating.ShouldBe(false);
        await locating.Received(1).DisposeAsync();

        // The box is drawn around the gear: (250, 160) on the screen is (150, 60) on the window's picture.
        using var saved = SKBitmap.Decode(result.ImagePath);
        saved.GetPixel(150, 60).ShouldNotBe(SKColors.White);
    }

    [Theory]
    [InlineData("email field", true)]
    [InlineData("Search BOX", true)]
    [InlineData("the name input", true)]
    [InlineData("notes text area", true)]
    [InlineData("the name text box", true)]
    [InlineData("the name textbox", true)]
    [InlineData("products search box", true)]
    [InlineData("find edit box", true)]
    [InlineData("settings icon", false)]
    [InlineData("remember me check box", false)]
    [InlineData("country combo box", false)]
    [InlineData("files list box", false)]
    [InlineData("about dialog box", false)]
    [InlineData("error message box", false)]
    [InlineData("the toolbox", false)]
    public async Task Find_in_pure_vision_asks_for_a_field_when_the_description_ends_in_a_field_word(string what, bool wantsField)
    {
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window));
        locating.Latest.Returns(Screen(Window));
        locating.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "None.", false));

        await new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision).FindAsync(1234, "App", what, Ct);

        await locating.Received(1).LocateAsync(Arg.Any<string>(), LocateCare.Act, wantsField, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Find_in_pure_vision_says_why_when_the_locator_gave_up()
    {
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window));
        locating.Latest.Returns(Screen(Window));
        locating.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(null, "The window is blank.", true));

        var result = await new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision).FindAsync(1234, "App", "settings icon", Ct);

        result.Found.ShouldBeFalse();
        result.Reason.ShouldBe("The AI gave up: The window is blank.");
    }

    [Fact]
    public async Task Find_then_click_on_a_drawn_box_clicks_it()
    {
        // Click reads the window again with a new adapter; on a changed picture the box the model drew isn't in that reading, so the model is asked again.
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(gear with { Id = 5 }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var clicked = await service.ClickAsync(1234, "App", found.Element!, Ct);

        clicked.Id.ShouldBe(5);
        await locating.Received(1).LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Find_then_type_into_a_drawn_box_asks_for_a_field()
    {
        var (locating, gear, located) = DrawnGear();
        var field = gear with { Id = 6, Role = "Edit" };
        locating.LocateAsync("Settings", LocateCare.Act, true, Arg.Any<CancellationToken>()).Returns(_ => located(field));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var typed = await service.TypeAsync(1234, "App", found.Element!, "cats", Ct);

        typed.Id.ShouldBe(6);
        await locating.Received(1).TypeAsync(ActionTarget.Element(6), "cats", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Find_then_click_on_a_drawn_box_that_went_away_clicks_nothing()
    {
        var (locating, _, _) = DrawnGear();
        locating.LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(new LocateResult(null, "No gear now.", false));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var e = await Should.ThrowAsync<InvalidOperationException>(() => service.ClickAsync(1234, "App", found.Element!, Ct));

        e.Message.ShouldBe("\"Settings\" is no longer on the screen.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // The tester chose to click what Find showed: something else the model points at on the changed picture is not clicked.
    [Fact]
    public async Task Find_then_click_does_nothing_when_the_model_finds_something_else()
    {
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(gear with { Id = 5, Name = "Delete", Bounds = new ScreenRect(300, 160, 20, 20) }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var e = await Should.ThrowAsync<InvalidOperationException>(() => service.ClickAsync(1234, "App", found.Element!, Ct));

        e.Message.ShouldBe("What VERA found changed since (now button \"Delete\"), so it did nothing. Find it again.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Asked again, the model may write the same name another way: "Settings" and "settings " are the same gear.
    [Fact]
    public async Task Find_then_click_goes_on_when_the_model_names_the_same_thing_another_way()
    {
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(gear with { Id = 5, Name = "settings " }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        await service.ClickAsync(1234, "App", found.Element!, Ct);

        await locating.Received(1).ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // A changed pixel (a blinking cursor, a clock) is enough for the model to be asked again; a box it draws on the same place is the same gear,
    // however it names it this time. The click lands inside the box the tester chose.
    [Fact]
    public async Task Find_then_click_goes_on_when_the_model_draws_the_same_box_with_other_words()
    {
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>())
            .Returns(_ => located(gear with { Id = 5, Role = "Image", Name = "Gear icon", Bounds = new ScreenRect(252, 161, 17, 18) }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var clicked = await service.ClickAsync(1234, "App", found.Element!, Ct);

        clicked.Name.ShouldBe("Gear icon");
        await locating.Received(1).ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // Chosen as "Send", the box on the same place read again as "Delete account" is not what the tester chose: nothing is clicked or typed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Find_then_act_does_nothing_when_the_same_place_is_read_again_as_another_risky_thing(bool type)
    {
        var (locating, gear, located) = DrawnGear();
        var send = gear with { Name = "Send" };
        locating.LocateAsync("send button", LocateCare.Act, Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => located(send), _ => located(send with { Id = 5, Name = "Delete account" }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "send button", Ct);

        var e = await Should.ThrowAsync<InvalidOperationException>(() => type
            ? service.TypeAsync(1234, "App", found.Element!, "hi", Ct, what: "send button")
            : service.ClickAsync(1234, "App", found.Element!, Ct, what: "send button"));

        e.Message.ShouldBe("button \"Send\" is now read as button \"Delete account\", so VERA did nothing. Find it again.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
        await locating.DidNotReceiveWithAnyArgs().TypeAsync(default!, default!, Ct);
    }

    // Find uses the rules from Settings, as a steps run does.
    [Fact]
    public async Task Find_then_click_checks_the_new_name_with_the_rules_it_was_given()
    {
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("Settings", LocateCare.Act, false, Arg.Any<CancellationToken>())
            .Returns(_ => located(gear with { Id = 5, Role = "Image", Name = "Gear icon", Bounds = new ScreenRect(252, 161, 17, 18) }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision, rules: new RiskRules([], ["gear"], []));
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var e = await Should.ThrowAsync<InvalidOperationException>(() => service.ClickAsync(1234, "App", found.Element!, Ct));

        e.Message.ShouldBe("button \"Settings\" is now read as image \"Gear icon\", so VERA did nothing. Find it again.");
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Find asked for a field; asked again before the click, the model must be asked the same way, or it may answer with the label next to it.
    [Theory]
    [InlineData("the email field")]
    [InlineData(null)]
    public async Task Find_then_click_on_a_field_asks_again_for_a_field(string? what)
    {
        var (locating, gear, located) = DrawnGear();
        var field = gear with { Role = "Edit", Name = "Email" };
        locating.LocateAsync("the email field", LocateCare.Act, true, Arg.Any<CancellationToken>()).Returns(_ => located(field));
        locating.LocateAsync("Email", LocateCare.Act, true, Arg.Any<CancellationToken>()).Returns(_ => located(field with { Id = 5 }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "the email field", Ct);

        var clicked = await service.ClickAsync(1234, "App", found.Element!, Ct, what: what);

        clicked.Name.ShouldBe("Email");
        await locating.DidNotReceive().LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), false, Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(clicked.Id), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Find_then_click_on_a_drawn_box_asks_again_with_what_the_tester_typed()
    {
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("settings icon", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(gear with { Id = 5 }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var clicked = await service.ClickAsync(1234, "App", found.Element!, Ct, what: "settings icon");

        clicked.Id.ShouldBe(5);
        await locating.DidNotReceive().LocateAsync("Settings", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await locating.Received(1).ClickAsync(ActionTarget.Element(5), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Find_then_type_into_an_unlabelled_drawn_box_asks_again_with_what_the_tester_typed()
    {
        var (locating, gear, located) = DrawnGear();
        var unlabelled = gear with { Name = "", Role = "Edit" };
        locating.LocateAsync("settings icon", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(unlabelled));
        locating.LocateAsync("settings icon", LocateCare.Act, true, Arg.Any<CancellationToken>()).Returns(_ => located(unlabelled with { Id = 6 }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        var typed = await service.TypeAsync(1234, "App", found.Element!, "cats", Ct, what: "settings icon");

        typed.Id.ShouldBe(6);
        await locating.DidNotReceive().LocateAsync("", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await locating.Received(1).TypeAsync(ActionTarget.Element(6), "cats", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unlabelled_drawn_box_without_what_the_tester_typed_is_gone_on_a_changed_picture()
    {
        var (locating, gear, located) = DrawnGear();
        locating.LocateAsync("settings icon", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(gear with { Name = "" }));
        locating.LocateAsync("", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(_ => located(gear with { Name = "", Id = 5 }));
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        await Should.ThrowAsync<InvalidOperationException>(() => service.ClickAsync(1234, "App", found.Element!, Ct));

        await locating.DidNotReceive().LocateAsync("", Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // OCR read the menu bar as one line: Click acts on the word the tester typed, not on the line's middle.
    [Fact]
    public async Task Find_then_click_on_a_word_of_a_line_clicks_that_word()
    {
        var bar = new UiElement(1, VisionRoles.ReadText, "File Edit Selection View", new ScreenRect(110, 110, 160, 14), true, "vision:ReadText:File Edit Selection View", "File Edit Selection View", ElementSource.Vision);
        var file = bar with { Id = 2, Name = "File", Value = "File", Bounds = new ScreenRect(110, 110, 30, 14), Locator = "vision:ReadText:File" };
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, bar));
        locating.Latest.Returns(Screen(Window, bar));
        locating.LocateAsync("File", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(new LocateResult(bar, "The menu bar", false));
        locating.Narrow(bar, "File").Returns(file);
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "File", Ct);

        var clicked = await service.ClickAsync(1234, "App", found.Element!, Ct, what: "File");

        clicked.ShouldBe(file);
        await locating.Received(1).ClickAsync(ActionTarget.Element(2), ClickKind.Left, Arg.Any<CancellationToken>());
    }

    // Asked again, a line VERA read on the approved box's place may narrow to words outside it: that is not what was chosen, so nothing is clicked.
    [Fact]
    public async Task Click_does_nothing_when_narrowing_a_line_found_on_the_same_place_leaves_the_approved_box()
    {
        var (locating, gear, located) = DrawnGear();
        var line = new UiElement(7, VisionRoles.ReadText, "Settings and more", new ScreenRect(210, 160, 100, 20), true, "vision:ReadText:Settings and more", "Settings and more", ElementSource.Vision);
        var word = line with { Id = 8, Name = "Settings", Value = "Settings", Bounds = new ScreenRect(210, 160, 40, 20) };
        locating.LocateAsync("settings icon", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => located(gear), _ => located(line));
        locating.Narrow(line, "settings icon").Returns(word);
        var service = new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision);
        var found = await service.FindAsync(1234, "App", "settings icon", Ct);

        await Should.ThrowAsync<InvalidOperationException>(() => service.ClickAsync(1234, "App", found.Element!, Ct, what: "settings icon"));

        await locating.DidNotReceiveWithAnyArgs().ClickAsync(default!, default, Ct);
    }

    // Find in Pure Computer Vision draws a box for the gear; every new reading is of a changed picture, without the box.
    private static (ILocatingAdapter Locating, UiElement Gear, Func<UiElement, LocateResult> Located) DrawnGear()
    {
        var line = new UiElement(1, VisionRoles.ReadText, "Welcome", new ScreenRect(110, 110, 80, 14), true, "ReadText:Welcome", null, ElementSource.Vision);
        var gear = new UiElement(2, "Button", "Settings", new ScreenRect(250, 160, 20, 20), true, "Button:Settings", null, ElementSource.Vision);
        var read = Screen(Window, line);
        var latest = read;
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(_ => latest = read);
        locating.Latest.Returns(_ => latest);
        LocateResult Located(UiElement found)
        {
            latest = read with { Elements = [Window, line, found] };
            return new LocateResult(found, "The gear", false);
        }

        locating.LocateAsync("settings icon", LocateCare.Act, false, Arg.Any<CancellationToken>()).Returns(_ => Located(gear));
        return (locating, gear, Located);
    }

    [Fact]
    public async Task Find_in_pure_vision_does_not_return_an_element_missing_from_the_reading()
    {
        var gear = new UiElement(9, "Button", "Settings", new ScreenRect(250, 160, 20, 20), true, "Button:Settings", null, ElementSource.Vision);
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window));
        locating.Latest.Returns(Screen(Window));
        locating.LocateAsync(Arg.Any<string>(), Arg.Any<LocateCare>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(new LocateResult(gear, "The gear", false));

        var result = await new FindElementService(_ => locating, _llm, _output, mode: InteractionMode.Vision).FindAsync(1234, "App", "settings icon", Ct);

        result.Found.ShouldBeFalse();
        result.Reason.ShouldBe("VERA lost the element it found. Try again.");
    }

    // A model may call Notepad's page a button: Find then offered only a click.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Find_says_an_editors_page_can_be_typed_into(bool knows)
    {
        var page = new UiElement(1, "Button", "Document", new ScreenRect(100, 120, 200, 80), true, "vision:Button:Document", Source: ElementSource.Vision);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, page));
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "The page"));
        var service = new FindElementService(_ => _adapter, _llm, _output, mode: InteractionMode.Vision, knowledge: knows ? UiKnowledge.Default : null);

        var found = (await service.FindAsync(1234, "App", "the document", Ct)).Element.ShouldNotBeNull();

        FindElementService.AcceptsText(found).ShouldBe(knows);

        // The next reading calls it a button again; it is still the page that was found.
        await service.TypeAsync(1234, "App", found, "hello", Ct, what: "the document");
        await _adapter.Received(1).TypeAsync(ActionTarget.Element(1), "hello", Arg.Any<CancellationToken>());
    }

    // Find shows what the model picked: what doesn't fit is the tester's to judge.
    [Fact]
    public async Task Find_doesnt_doubt_a_big_button()
    {
        var big = new UiElement(1, "Button", "Start game", new ScreenRect(100, 120, 200, 80), true, "vision:Button:Start game", Source: ElementSource.Vision);
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Screen(Window, big));
        ModelAnswers(new AgentAction(AgentActionType.Click, ActionTarget.Element(1), null, "The button"));

        var result = await new FindElementService(_ => _adapter, _llm, _output, mode: InteractionMode.Vision, knowledge: UiKnowledge.Default).FindAsync(1234, "App", "the start button", Ct);

        result.Element.ShouldBe(big);
        await _llm.Received(1).DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>());
    }

    private FindElementService NewService(ITextReader? reader = null) => new(_ => _adapter, _llm, _output, textReader: reader);

    private void ModelAnswers(AgentAction action) =>
        _llm.DecideNextActionAsync(Arg.Any<TestTask>(), Arg.Any<ScreenState>(), Arg.Any<IReadOnlyList<AgentStep>>(), Arg.Any<CancellationToken>()).Returns(action);

    private static ScreenState Screen(params UiElement[] elements)
    {
        using var bitmap = new SKBitmap(200, 100);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return new ScreenState("App", elements, png.ToArray(), []);
    }
}
