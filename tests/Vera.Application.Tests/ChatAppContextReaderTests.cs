using Vera.Core;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class ChatAppContextReaderTests
{
    private static readonly UiElement Window = new(0, "Window", "Fresh title", new ScreenRect(0, 0, 200, 100), true, "window");
    private static readonly UiElement Save = new(1, "Button", "Save", new ScreenRect(10, 10, 50, 20), true, "save");

    private readonly IAppAdapter _adapter = Substitute.For<IAppAdapter>();
    private readonly IRunningAppSource _runningApps = Substitute.For<IRunningAppSource>();

    public ChatAppContextReaderTests()
    {
        _runningApps.List().Returns([]);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_window_is_read_by_process_id()
    {
        ScreenShows("Fresh title", Window, Save);

        var app = await NewReader().ReadAsync(1234, "Notepad", "Picker title", Ct);

        await _adapter.Received(1).StartAsync(Arg.Is<AppTarget>(t => t.ProcessId == 1234), Arg.Any<CancellationToken>());
        app.ProcessId.ShouldBe(1234);
        app.Name.ShouldBe("Notepad");
        app.Elements.ShouldBe([Window, Save]);
        app.ElementCount.ShouldBe(1);
        app.Problem.ShouldBeNull();
    }

    // #140: the chat gets the text VERA read too; it isn't counted as an element.
    [Fact]
    public async Task The_text_in_the_window_is_read_too()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Fresh title", [Window, Save], Png(200, 100), []));
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Total: 42 lei", new ScreenRect(10, 60, 90, 14), 0.9)]);

        var app = await NewReader(reader).ReadAsync(1234, "Shop", "Picker title", Ct);

        app.Elements.Where(TextLines.Is).Select(e => e.Name).ShouldBe(["Total: 42 lei"]);
        app.ElementCount.ShouldBe(1);
        app.TextLineCount.ShouldBe(1);
        app.ScreenTextKeptBack.ShouldBeFalse();
    }

    [Fact]
    public async Task Text_kept_back_for_a_password_is_said()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Fresh title", [Window, Save], Png(200, 100), []));
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Password", new ScreenRect(10, 60, 90, 14), 0.9)]);

        var app = await NewReader(reader).ReadAsync(1234, "Shop", "Picker title", Ct);

        app.TextLineCount.ShouldBe(0);
        app.ScreenTextKeptBack.ShouldBeTrue();
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SkiaSharp.SKBitmap(width, height);
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    // #44: the adapter tells an app's windows apart by the picked title, as Find and the steps runner already asked it to.
    [Fact]
    public async Task The_adapter_is_told_the_picked_windows_title()
    {
        ScreenShows("Fresh title", Window);

        await NewReader().ReadAsync(1234, "brave.exe", "Picker title", Ct);

        await _adapter.Received(1).StartAsync(Arg.Is<AppTarget>(t => t.Name == "Picker title"), Arg.Any<CancellationToken>());
    }

    // #58: every read brings the app to the front; the tester's window must come back, also when the window couldn't be read.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VERAs_window_comes_back_after_each_read(bool readWorks)
    {
        var window = new FrontWindow(77);
        var front = Substitute.For<IFrontWindow>();
        front.Current().Returns(window);
        if (readWorks)
        {
            ScreenShows("Fresh title", Window);
        }
        else
        {
            _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException<ScreenState>(new InvalidOperationException("gone")));
        }

        await new ChatAppContextReader(_ => _adapter, _runningApps, front).ReadAsync(1234, "Notepad", "Picker title", Ct);

        await front.Received(1).BringBackAsync(window, CancellationToken.None);
    }

    [Fact]
    public async Task The_title_read_now_wins_over_the_one_from_the_picker()
    {
        ScreenShows("Fresh title", Window);

        var app = await NewReader().ReadAsync(1234, "Notepad", "Picker title", Ct);

        app.WindowTitle.ShouldBe("Fresh title");
    }

    [Fact]
    public async Task Without_a_title_now_the_one_from_the_picker_stays()
    {
        ScreenShows("", Window);

        var app = await NewReader().ReadAsync(1234, "Notepad", "Picker title", Ct);

        app.WindowTitle.ShouldBe("Picker title");
    }

    [Fact]
    public async Task A_window_that_cannot_be_read_gives_no_elements_and_the_reason()
    {
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>())
            .Returns<ScreenState>(_ => throw new InvalidOperationException("The app's window is minimized."));

        var app = await NewReader().ReadAsync(1234, "Notepad", "Picker title", Ct);

        app.Elements.ShouldBeEmpty();
        app.WindowTitle.ShouldBe("Picker title");
        app.Problem.ShouldBe("The app's window is minimized.");
    }

    [Fact]
    public async Task The_adapter_is_disposed()
    {
        ScreenShows("Fresh title", Window);

        await NewReader().ReadAsync(1234, "Notepad", "Picker title", Ct);

        await _adapter.Received(1).DisposeAsync();
    }

    [Fact]
    public async Task The_listed_title_is_kept_with_the_read()
    {
        ScreenShows("Gmail - Opera", Window);
        ListShows(1234, "Gmail");

        var app = await NewReader().ReadAsync(1234, "Opera", "Gmail", Ct);

        app.ListedTitle.ShouldBe("Gmail");
    }

    [Fact]
    public async Task Another_listed_title_means_the_window_changed()
    {
        ScreenShows("Gmail - Opera", Window);
        ListShows(1234, "Gmail");
        var reader = NewReader();
        var app = await reader.ReadAsync(1234, "Opera", "Gmail", Ct);

        ListShows(1234, "YouTube");

        reader.TitleChanged(app).ShouldBeTrue();
    }

    [Fact]
    public async Task The_same_listed_title_means_no_change()
    {
        ScreenShows("Gmail - Opera", Window);
        ListShows(1234, "Gmail");
        var reader = NewReader();

        var app = await reader.ReadAsync(1234, "Opera", "Gmail", Ct);

        reader.TitleChanged(app).ShouldBeFalse();
    }

    [Theory]
    [InlineData(1234, "")]
    [InlineData(9999, "YouTube")]
    public async Task No_title_now_or_a_gone_app_is_not_a_change(int listedProcessId, string listedTitle)
    {
        ScreenShows("Gmail - Opera", Window);
        ListShows(1234, "Gmail");
        var reader = NewReader();
        var app = await reader.ReadAsync(1234, "Opera", "Gmail", Ct);

        ListShows(listedProcessId, listedTitle);

        reader.TitleChanged(app).ShouldBeFalse();
    }

    [Fact]
    public async Task A_title_that_appears_after_a_read_without_one_is_a_change()
    {
        ScreenShows("", Window);
        var reader = NewReader();
        var app = await reader.ReadAsync(1234, "Opera", "", Ct);

        ListShows(1234, "YouTube");

        reader.TitleChanged(app).ShouldBeTrue();
    }

    // A browser lists one row per window; the chat follows the picked one and ignores the other's tabs.
    [Fact]
    public async Task Only_the_picked_windows_title_counts_when_the_app_has_several()
    {
        ScreenShows("Gmail - Opera", Window);
        _runningApps.List().Returns([new RunningAppInfo(1234, "Opera", "News", 11), new RunningAppInfo(1234, "Opera", "Gmail", 22)]);
        var reader = NewReader();

        var app = await reader.ReadAsync(1234, "Opera", "Gmail", Ct, window: 22);

        await _adapter.Received(1).StartAsync(Arg.Is<AppTarget>(t => t.Window == 22), Arg.Any<CancellationToken>());
        app.Window.ShouldBe(22);
        app.ListedTitle.ShouldBe("Gmail");
        _runningApps.List().Returns([new RunningAppInfo(1234, "Opera", "Sports", 11), new RunningAppInfo(1234, "Opera", "Gmail", 22)]);
        reader.TitleChanged(app).ShouldBeFalse();
        _runningApps.List().Returns([new RunningAppInfo(1234, "Opera", "Sports", 11), new RunningAppInfo(1234, "Opera", "YouTube", 22)]);
        reader.TitleChanged(app).ShouldBeTrue();
    }

    private void ListShows(int processId, string title) =>
        _runningApps.List().Returns([new RunningAppInfo(processId, "Opera", title)]);

    private void ScreenShows(string title, params UiElement[] elements) =>
        _adapter.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState(title, elements, ReadOnlyMemory<byte>.Empty, []));

    [Fact]
    public async Task Reading_in_vision_mode_uses_a_vision_target()
    {
        ScreenShows("Fresh title", Window);
        AppTarget? seen = null;

        await new ChatAppContextReader(t => { seen = t; return _adapter; }, _runningApps, mode: InteractionMode.Vision).ReadAsync(1234, "Notepad", "Picker title", Ct);

        seen.ShouldNotBeNull().Mode.ShouldBe(InteractionMode.Vision);
    }

    [Fact]
    public async Task Reading_again_first_forgets_the_pictures_already_read()
    {
        ScreenShows("Fresh title", Window, Save);
        var forgot = 0;
        var reader = new ChatAppContextReader(_ => _adapter, _runningApps, forgetReadings: () => forgot++);

        await reader.ReadAsync(1234, "Notepad", "Picker title", Ct);
        forgot.ShouldBe(0);

        var app = await reader.ReadAgainAsync(1234, "Notepad", "Picker title", Ct);

        forgot.ShouldBe(1);
        app.Elements.ShouldBe([Window, Save]);
    }

    // Read with OCR, the window's elements are its lines already: the same lines must not be listed again as text.
    [Fact]
    public async Task Reading_with_ocr_doesnt_list_the_lines_twice()
    {
        var locating = OcrReading(Png(200, 100), Window, Total);
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(
            [new ScreenText("Total: 42 lei", new ScreenRect(10, 60, 90, 14), 0.9), new ScreenText("Pay now", new ScreenRect(10, 80, 60, 14), 0.9)]);

        var app = await new ChatAppContextReader(_ => locating, _runningApps, textReader: reader, mode: InteractionMode.Vision).ReadAsync(1234, "Shop", "Picker title", Ct);

        app.Elements.ShouldBe([Window, Total]);
        app.Elements.Where(TextLines.Is).ShouldBeEmpty();
        app.Texts.Select(t => t.Text).ShouldBe(["Total: 42 lei", "Pay now"]);
    }

    // Read with OCR, the model never lists the window; asking for everything on it lists it with the model, once, for that request.
    [Fact]
    public async Task Asking_the_chat_for_everything_on_the_screen_lists_it_with_the_model()
    {
        var picture = Png(200, 100);
        var window = Window with { Bounds = new ScreenRect(300, 200, 200, 100) };
        var locating = OcrReading(picture, window, Total);
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
        [
            new DetectedElement("Button", "Pay", new ScreenRect(120, 70, 50, 20)),
            new DetectedElement("Button", "Settings", new ScreenRect(170, 5, 20, 20)),
            new DetectedElement("Button", "Pay", new ScreenRect(10, 70, 50, 20)),
        ]);
        var listedFor = new List<int>();
        var reader = new ChatAppContextReader(_ => locating, _runningApps, mode: InteractionMode.Vision, listAll: id => { listedFor.Add(id); return model; });

        var app = await reader.ReadAllAsync(1234, "Shop", "Picker title", Ct);

        listedFor.ShouldBe([1234]);
        await model.Received(1).DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), "Fresh title", Arg.Any<CancellationToken>());
        app.Elements[0].ShouldBe(window);
        app.Elements.Skip(1).Select(e => (e.Id, e.Role, e.Name, e.Bounds, e.Locator, e.Source)).ShouldBe(
        [
            (1, "Button", "Settings", new ScreenRect(470, 205, 20, 20), "vision:Button:Settings", ElementSource.Vision),
            (2, "Button", "Pay", new ScreenRect(310, 270, 50, 20), "vision:Button:Pay", ElementSource.Vision),
            (3, "Button", "Pay", new ScreenRect(420, 270, 50, 20), "vision:Button:Pay#2", ElementSource.Vision),
        ]);
        app.ElementCount.ShouldBe(3);

        // An ordinary read afterwards doesn't ask the model to list the window again.
        await reader.ReadAsync(1234, "Shop", "Picker title", Ct);
        await model.Received(1).DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // When the model lists the elements anyway (the UI tree, or Vision:Reading ModelList), everything is already there.
    [Fact]
    public async Task Asking_for_everything_without_ocr_reading_reads_as_always()
    {
        ScreenShows("Fresh title", Window, Save);
        var model = Substitute.For<IElementDetector>();

        var app = await new ChatAppContextReader(_ => _adapter, _runningApps, listAll: _ => model).ReadAllAsync(1234, "Notepad", "Picker title", Ct);

        app.Elements.ShouldBe([Window, Save]);
        await model.DidNotReceive().DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // The model that lists everything is as slow as it can be: the read ends with a problem the chat shows, not a hang.
    [Fact]
    public async Task Listing_everything_gives_up_when_the_model_takes_too_long()
    {
        var locating = OcrReading(Png(200, 100), Window, Total);
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.Delay(Timeout.Infinite, call.Arg<CancellationToken>()).ContinueWith(_ => (IReadOnlyList<DetectedElement>)[], TaskContinuationOptions.OnlyOnFaulted));
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var reader = new ChatAppContextReader(_ => locating, _runningApps, mode: InteractionMode.Vision, listAll: _ => model, time: time);

        var read = reader.ReadAllAsync(1234, "Shop", "Picker title", Ct);
        await Task.Yield();
        time.Advance(ChatAppContextReader.ListAllLimit);
        var app = await read;

        app.Problem.ShouldBe("The model took longer than 90 s to find the elements. Try again, or pick a faster model in Settings.");
    }

    // OCR that fell back to the model's list already has every element: asking again would cost another model call.
    [Fact]
    public async Task Asking_for_everything_when_ocr_fell_back_to_the_model_list_doesnt_ask_again()
    {
        var locating = OcrReading(Png(200, 100), Window, Save);
        locating.ListedByModel.Returns(true);
        var model = Substitute.For<IElementDetector>();

        var app = await new ChatAppContextReader(_ => locating, _runningApps, mode: InteractionMode.Vision, listAll: _ => model).ReadAllAsync(1234, "Shop", "Picker title", Ct);

        app.Elements.ShouldBe([Window, Save]);
        await model.DidNotReceive().DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // A box the locator drew earlier joins the lines read with OCR: the window is still read with OCR, so everything on it is still listed.
    [Fact]
    public async Task Asking_for_everything_after_a_box_was_found_still_lists_it_with_the_model()
    {
        var gear = new UiElement(2, "Button", "Settings", new ScreenRect(170, 5, 20, 20), true, "vision:Button:Settings", Source: ElementSource.Vision);
        var locating = OcrReading(Png(200, 100), Window, Total, gear);
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([new DetectedElement("Button", "Pay", new ScreenRect(120, 70, 50, 20))]);

        var app = await new ChatAppContextReader(_ => locating, _runningApps, mode: InteractionMode.Vision, listAll: _ => model).ReadAllAsync(1234, "Shop", "Picker title", Ct);

        await model.Received(1).DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        app.Elements.Skip(1).Select(e => e.Name).ShouldBe(["Pay"]);
    }

    // The model's list goes to the chat and is printed like every other reading: a secret VERA typed that the app shows elsewhere is hidden in it too.
    [Fact]
    public async Task Everything_the_model_lists_has_the_typed_secrets_hidden()
    {
        var trail = new SecretTrail();
        trail.Typed(1234, new UiElement(5, "Edit", "Password", new ScreenRect(10, 40, 80, 14), true, "vision:Edit:Password", Source: ElementSource.Vision), ["s3cretValue"]);
        var locating = OcrReading(Png(200, 100), Window, Total);
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns([new DetectedElement("Button", "Signed in as s3cretValue", new ScreenRect(120, 70, 70, 20))]);

        var app = await new ChatAppContextReader(_ => locating, _runningApps, trail: trail, mode: InteractionMode.Vision, listAll: _ => model)
            .ReadAllAsync(1234, "Shop", "Picker title", Ct);

        app.Elements.Skip(1).Select(e => e.Name).ShouldBe([$"Signed in as {SecretPlaceholder.MaskText}"]);
    }

    // The chat only re-reads for /elements when OCR reads the window; with Vision:Reading ModelList the list is there already.
    [Fact]
    public async Task Only_a_window_read_with_ocr_is_read_again_for_everything()
    {
        var model = Substitute.For<IElementDetector>();
        var ocr = OcrReading(Png(10, 10), Window);
        var listing = new ChatAppContextReader(_ => ocr, _runningApps, mode: InteractionMode.Vision, listAll: _ => model);
        var modelList = new ChatAppContextReader(_ => _adapter, _runningApps, mode: InteractionMode.Vision, listAll: _ => model);

        (await listing.ReadsWithOcrAsync(1234, "Shop")).ShouldBeTrue();
        (await modelList.ReadsWithOcrAsync(1234, "Shop")).ShouldBeFalse();
    }

    private static readonly UiElement Total = new(1, VisionRoles.ReadText, "Total: 42 lei", new ScreenRect(10, 60, 90, 14), true, "vision:ReadText:Total: 42 lei", Source: ElementSource.Vision);

    private static ILocatingAdapter OcrReading(byte[] picture, params UiElement[] elements)
    {
        var locating = Substitute.For<ILocatingAdapter>();
        locating.CanLocate.Returns(true);
        locating.GetScreenStateAsync(Arg.Any<CancellationToken>()).Returns(new ScreenState("Fresh title", elements, picture, []));
        return locating;
    }

    private ChatAppContextReader NewReader(ITextReader? reader = null) => new(_ => _adapter, _runningApps, textReader: reader);
}
