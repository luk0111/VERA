using Microsoft.Extensions.AI;

using SkiaSharp;

using Vera.Core;

namespace Vera.Llm.Tests;

/// <summary>Plain black boxes over private things on the picture, before it goes to a model that doesn't run on this computer (#31).</summary>
public sealed class ScreenPrivacyTests
{
    private static readonly UiElement Window = new(0, "Window", "Shop - Sign in", new ScreenRect(100, 100, 400, 300), true, "window");
    private static readonly UiElement Password = new(1, "Edit", "Password", new ScreenRect(150, 150, 200, 30), true, "pw", null);
    private static readonly UiElement User = new(2, "Edit", "Username", new ScreenRect(150, 200, 200, 30), true, "user", "jane.doe");
    private static readonly UiElement Search = new(3, "Edit", "Search", new ScreenRect(150, 250, 200, 30), true, "q", "cats");
    private static readonly UiElement SignIn = new(4, "Button", "Sign in", new ScreenRect(150, 320, 100, 30), true, "go");

    private static readonly TestTask SignInTask = new("Sign in", "Signed in", new AppTarget("Shop", AppPlatform.Desktop, ""));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Password_fields_are_covered_whether_or_not_anything_is_typed()
    {
        using var picture = Covered(Screen(Window, Password, Search, SignIn));

        IsBlack(picture, Password).ShouldBeTrue();
        IsBlack(picture, Search).ShouldBeFalse();
        IsBlack(picture, SignIn).ShouldBeFalse();
    }

    [Fact]
    public void A_login_field_is_covered_once_something_is_typed_in_it()
    {
        using var typed = Covered(Screen(Window, User));
        using var empty = Covered(Screen(Window, User with { Value = "" }));

        IsBlack(typed, User).ShouldBeTrue();
        IsBlack(empty, User).ShouldBeFalse();
    }

    // A Mac screenshot has two pixels per screen point.
    [Fact]
    public void The_box_lands_on_the_field_on_a_Retina_picture()
    {
        using var picture = Covered(Screen(Window, Password) with { ScreenshotPng = SetOfMarksTests.WhitePng(800, 600) });

        picture.GetPixel(2 * (250 - 100), 2 * (165 - 100)).ShouldBe(SKColors.Black);
        picture.GetPixel(2 * (250 - 100), 2 * (215 - 100)).ShouldBe(SKColors.White);
    }

    [Fact]
    public void Nothing_private_leaves_the_picture_as_it_was()
    {
        var screen = Screen(Window, Search, SignIn);

        ScreenPrivacy.Cover(screen, []).ShouldBeSameAs(screen);
    }

    [Fact]
    public async Task A_model_elsewhere_gets_the_covered_picture_and_one_on_this_computer_the_real_one()
    {
        var screen = Screen(Window, Password, SignIn);
        var hosted = new RecordingChatClient("""{"action":"click","target":4,"reason":"r"}""");
        var local = new RecordingChatClient("""{"action":"click","target":4,"reason":"r"}""");

        await new ChatLlmClient(hosted, hideWords: []).DecideNextActionAsync(SignInTask, screen, [], Ct);
        await new ChatLlmClient(local).DecideNextActionAsync(SignInTask, screen, [], Ct);

        Sent(hosted).ShouldNotBe(Sent(local));
        Sent(hosted).ShouldBe(ModelImage.Build(ScreenPrivacy.Cover(screen, []), Vision.ImagePipeline.Default).SentPng);
    }

    private static byte[] Sent(RecordingChatClient chat) => chat.Calls[0].Messages[^1].Contents.OfType<DataContent>().Single().Data.ToArray();

    private static ScreenState Screen(params UiElement[] elements) => new(elements[0].Name, elements, SetOfMarksTests.WhitePng(400, 300), []);

    private static SKBitmap Covered(ScreenState screen) => SKBitmap.Decode(ScreenPrivacy.Cover(screen, []).ScreenshotPng.ToArray());

    // The centre of the element, in the picture of the window.
    private static bool IsBlack(SKBitmap picture, UiElement e) =>
        picture.GetPixel(e.Bounds.X + (e.Bounds.Width / 2) - Window.Bounds.X, e.Bounds.Y + (e.Bounds.Height / 2) - Window.Bounds.Y) == SKColors.Black;
}
