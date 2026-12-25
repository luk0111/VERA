using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using SkiaSharp;

using Vera.Adapters.Desktop;
using Vera.Core;
using Vera.Files;
#if WINDOWS
using Vera.Input.Session;
#endif
using Vera.Llm;
using Vera.Vision;
using Vera.Vision.Detection;

namespace Vera.Application.Tests;

public sealed class ApplicationServiceCollectionExtensionsTests
{
    private static readonly Dictionary<string, string?> ValidConfig = new()
    {
        ["Llm:DefaultProfile"] = "local",
        ["Llm:Profiles:local:Provider"] = "Ollama",
        ["Llm:Profiles:local:DisplayName"] = "Local",
        ["Llm:Profiles:local:Endpoint"] = "http://localhost:11434",
        ["Llm:Profiles:local:Model"] = "qwen3-vl:8b",
        ["Llm:Profiles:local:ContextSize"] = "8192",
        ["Llm:Profiles:local:Think"] = "false",
    };

    [Fact]
    public void A_valid_configuration_builds_a_provider_that_creates_chat_sessions()
    {
        using var provider = Build(ValidConfig);

        var session = provider.GetRequiredService<ChatSession>();

        session.ProviderLabel.ShouldBe("Local");
        session.ModelName.ShouldBe("qwen3-vl:8b");
        provider.GetRequiredService<ChatSession>().ShouldNotBeSameAs(session);
        provider.GetRequiredService<LocalModelInfo>().ShouldBe(new LocalModelInfo("Local", "qwen3-vl:8b"));
    }

    [Fact]
    public void A_valid_configuration_registers_the_file_reader_with_the_default_limits()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<IFileReader>().ShouldNotBeNull();
        provider.GetRequiredService<IOptions<FileAccessOptions>>().Value.ShouldBe(new FileAccessOptions());
        provider.GetRequiredService<Func<string, ChatSession>>()("local").ShouldNotBeNull();
    }

    [Fact]
    public void This_system_reads_text_in_screenshots()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<ITextReader>().ShouldBeOfType<SamePictureTextReader>().Inner.GetType().Name.ShouldBe(OperatingSystem.IsWindows() ? "WindowsTextReader" : "MacTextReader");
    }

    [Fact]
    public void This_system_finds_faces_in_screenshots()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<IPictureFinder>().ShouldBeOfType<SamePictureFinder>().Inner.GetType().Name.ShouldBe(OperatingSystem.IsWindows() ? "WindowsPictureFinder" : "MacPictureFinder");
    }

    // The leak found on 24 Nov, with the real text recognition: once a password is shown, it is read. Names and passwords are made up.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Real_text_reading_of_a_login_screen_gives_the_model_nothing_private(bool shown)
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses Apple's text recognition.");

        var sent = await ToModelAsync("Opera", Picture("Email", "jane.doe@example.com", "Username", "janed123", "Password", shown ? "Summer2026!" : "•••••••••••"));

        sent.ShouldNotContain("Summer2026");
        sent.ShouldNotContain("janed");
        sent.ShouldNotContain("example.com");
    }

    [Fact]
    public async Task Real_text_reading_of_a_profile_page_hides_the_email_and_username()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Uses Apple's text recognition.");

        var sent = await ToModelAsync("Profile", Picture("Signed in as jane.doe@example.com", "Username", "janed123", "Orders"));

        sent.ShouldNotContain("jane");
        sent.ShouldContain("Orders");
    }

    // What the chat would send Gemini about a window showing the picture: read, listed, then cleaned.
    private static async Task<string> ToModelAsync(string title, byte[] png)
    {
        using var provider = Build(ValidConfig);
        var reader = provider.GetRequiredService<ITextReader>();
        var window = new UiElement(0, "Window", title, new ScreenRect(0, 0, 900, 600), true, "window");
        var screen = await ScreenTextReading.AddAsync(reader, new ScreenState(title, [window], png, []), TestContext.Current.CancellationToken);
        screen.Texts.ShouldNotBeEmpty();
        var app = new ChatAppContext(1, "App", title, screen.Elements, ScreenTextKeptBack: ScreenTextReading.KeptBack(screen));
        return PersonalData.HideInAppData(ChatSession.DescribeApp(app, isWindows: false), []);
    }

    private static byte[] Picture(params string[] lines)
    {
        using var surface = SKSurface.Create(new SKImageInfo(900, 600));
        surface.Canvas.Clear(SKColors.White);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using var font = new SKFont { Size = 28 };
        for (var i = 0; i < lines.Length; i++)
        {
            surface.Canvas.DrawText(lines[i], 60, 80 + (i * 55), SKTextAlign.Left, font, paint);
        }

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

#if WINDOWS
    [Fact]
    public void Pure_cv_recording_is_registered_on_Windows()
    {
        using var provider = Build(ValidConfig);

        provider.GetService<Func<AppTarget, CancellationToken, IAsyncEnumerable<RecordedAction>>>().ShouldNotBeNull();
    }
#endif

    [Fact]
    public void The_Files_section_sets_the_limits_of_the_file_reader()
    {
        var config = new Dictionary<string, string?>(ValidConfig) { ["Files:MaxCharsPerRead"] = "9000", ["Files:MaxFileSizeMb"] = "7" };
        using var provider = Build(config);

        var options = provider.GetRequiredService<IOptions<FileAccessOptions>>().Value;

        options.MaxCharsPerRead.ShouldBe(9000);
        options.MaxFileSizeMb.ShouldBe(7);
    }

    [Theory]
    [InlineData("Files:MaxCharsPerRead", "0")]
    [InlineData("Files:MaxFileSizeMb", "-1")]
    [InlineData("Files:MaxCharsPerReed", "4000")]
    public void A_mistake_in_the_Files_section_is_a_configuration_error_at_start(string key, string value)
    {
        var config = new Dictionary<string, string?>(ValidConfig) { [key] = value };

        var error = Should.Throw<VeraConfigurationException>(() => Build(config));

        error.Message.ShouldStartWith("'Files' in appsettings.json:");
    }

    [Fact]
    public void A_valid_configuration_also_creates_find_element_services()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<FindElementService>().ShouldNotBeNull();
    }

    [Fact]
    public void A_valid_configuration_also_creates_step_runners()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<StepRunner>().ShouldNotBeNull();
        provider.GetRequiredService<Func<string, InteractionMode, StepRunner>>()("local", InteractionMode.UiTree).ShouldNotBeNull();
    }

    [Fact]
    public void A_valid_configuration_also_creates_the_chat_app_reader()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<ChatAppContextReader>().ShouldNotBeNull();
    }

    [Fact]
    public void Adapters_are_new_each_time_and_not_held_by_the_container()
    {
        var provider = Build(ValidConfig);
        var newAdapter = provider.GetRequiredService<Func<IAppAdapter>>();

        newAdapter().ShouldNotBeSameAs(newAdapter());

        // The container would throw here if it tracked an adapter, since adapters are only IAsyncDisposable.
        Should.NotThrow(provider.Dispose);
    }

    [Fact]
    public void The_profile_is_bound_from_configuration()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<LlmProfile>().ShouldBe(new LlmProfile
        {
            Name = "local",
            Provider = "Ollama",
            DisplayName = "Local",
            Endpoint = "http://localhost:11434",
            Model = "qwen3-vl:8b",
            ContextSize = 8192,
            Think = false,
        });
    }

    [Fact]
    public void A_missing_Llm_section_gives_a_clear_error()
    {
        var error = Should.Throw<VeraConfigurationException>(() => Build([]));

        error.Message.ShouldBe("The 'Llm' section is missing from appsettings.json.");
    }

    [Fact]
    public void A_wrong_DefaultProfile_name_gives_a_clear_error()
    {
        var config = new Dictionary<string, string?>(ValidConfig) { ["Llm:DefaultProfile"] = "nope" };

        var error = Should.Throw<VeraConfigurationException>(() => Build(config));

        error.Message.ShouldBe("'Llm:DefaultProfile' is 'nope', but there is no profile 'Llm:Profiles:nope' in appsettings.json.");
    }

    [Fact]
    public void An_unknown_provider_gives_a_clear_error()
    {
        var config = new Dictionary<string, string?>(ValidConfig) { ["Llm:Profiles:local:Provider"] = "Anthropic" };

        var error = Should.Throw<VeraConfigurationException>(() => Build(config));

        error.Message.ShouldBe("Model profile 'local': Provider 'Anthropic' is not implemented yet.");
    }

    private static Dictionary<string, string?> WithGemini(Dictionary<string, string?> values) => new(values)
    {
        ["Llm:Profiles:gemini:Provider"] = "Gemini",
        ["Llm:Profiles:gemini:DisplayName"] = "Gemini",
        ["Llm:Profiles:gemini:Endpoint"] = "https://generativelanguage.googleapis.com",
        ["Llm:Profiles:gemini:Model"] = "gemini-3.5-flash-lite",
        ["Llm:Profiles:gemini:ContextSize"] = "0",
        ["Llm:Profiles:gemini:Think"] = "false",
        ["Llm:Profiles:gemini:ApiKeyName"] = "gemini",
    };

    [Fact]
    public void Chat_sessions_can_be_created_for_each_configured_profile()
    {
        using var provider = Build(WithGemini(ValidConfig));
        var newChat = provider.GetRequiredService<Func<string, ChatSession>>();

        var gemini = newChat("gemini");
        var local = newChat("local");

        gemini.ProviderLabel.ShouldBe("Gemini");
        gemini.ModelName.ShouldBe("gemini-3.5-flash-lite");
        local.ProviderLabel.ShouldBe("Local");
        newChat("gemini").ShouldNotBeSameAs(gemini);
        provider.GetRequiredService<ChatSession>().ProviderLabel.ShouldBe("Local");
    }

    [Fact]
    public void The_configured_models_are_listed_with_the_default_first()
    {
        var config = WithGemini(ValidConfig);
        config["Llm:DefaultProfile"] = "gemini";
        using var provider = Build(config);

        provider.GetRequiredService<IReadOnlyList<ConfiguredModel>>().ShouldBe(
        [
            new ConfiguredModel("gemini", "Gemini", "Gemini", "gemini-3.5-flash-lite", NeedsApiKey: true, ApiKeyName: "gemini"),
            new ConfiguredModel("local", "Ollama", "Local", "qwen3-vl:8b", NeedsApiKey: false, ApiKeyName: ""),
        ]);
    }

    [Fact]
    public void A_secret_store_is_registered()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<ISecretStore>().ShouldNotBeNull();
    }

    // So a tester pastes the key once, not in every new terminal.
    [Fact]
    public void Keys_can_be_saved_on_a_Mac_and_on_Windows()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsWindows(), "Only a Mac and Windows have a password store VERA uses.");
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<IApiKeyStore>().ShouldNotBeOfType<EnvironmentSecretStore>();
    }

    [Fact]
    public void Model_keys_have_their_own_store_kept_in_the_same_place_for_now()
    {
        using var provider = Build(ValidConfig);

        provider.GetRequiredService<IApiKeyStore>().ShouldBeSameAs(provider.GetRequiredService<ISecretStore>());
    }

    [Fact]
    public void A_Gemini_profile_without_an_ApiKeyName_gives_a_clear_error()
    {
        var config = WithGemini(ValidConfig);
        config.Remove("Llm:Profiles:gemini:ApiKeyName");

        var error = Should.Throw<VeraConfigurationException>(() => Build(config));

        error.Message.ShouldBe("Model profile 'gemini': Provider 'Gemini' needs an 'ApiKeyName' (the name of the secret that holds the key, e.g. gemini).");
    }

    [Fact]
    public void A_non_default_profile_is_validated_too()
    {
        var config = WithGemini(ValidConfig);
        config["Llm:Profiles:gemini:Endpoint"] = "not a url";

        var error = Should.Throw<VeraConfigurationException>(() => Build(config));

        error.Message.ShouldStartWith("Model profile 'gemini' has no valid 'Endpoint'");
    }

    [Theory]
    [InlineData("local")]
    [InlineData("gemini")]
    public void Each_profile_gets_a_vision_find_service(string profile)
    {
        using var provider = Build(WithGemini(ValidConfig));

        provider.GetRequiredService<Func<string, InteractionMode, FindElementService>>()(profile, InteractionMode.Vision).ShouldNotBeNull();
        provider.GetRequiredService<Func<string, InteractionMode, StepRunner>>()(profile, InteractionMode.Vision).ShouldNotBeNull();
        provider.GetRequiredService<Func<string, InteractionMode, ChatAppContextReader>>()(profile, InteractionMode.Vision).ShouldNotBeNull();
        provider.GetRequiredService<Func<string, InteractionMode, VisionPreviewService>>()(profile, InteractionMode.Vision).ShouldNotBeNull();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void A_company_can_forbid_leaving_private_text_uncovered(string? setting, bool allowed)
    {
        var config = WithGemini(ValidConfig);
        config["Privacy:AllowUncovered"] = setting;
        using var provider = Build(config);

        provider.GetRequiredService<PrivacyChoices>().AllowUncovered.ShouldBe(allowed);
    }

    // Read as "allowed", a mistake in the lock would leave private text uncovered without anyone knowing.
    [Fact]
    public void A_mistake_in_the_lock_is_a_clear_error()
    {
        var config = WithGemini(ValidConfig);
        config["Privacy:AllowUncovered"] = "no";

        Should.Throw<VeraConfigurationException>(() => Build(config)).Message.ShouldContain("Privacy:AllowUncovered");
    }

    // Computer vision's own picture: covered for a model elsewhere, sent as it is to one on this computer (#31).
    [Theory]
    [InlineData("gemini", true)]
    [InlineData("local", false)]
    public async Task The_picture_computer_vision_sends_is_covered_only_for_a_model_elsewhere(string profile, bool covered)
    {
        var ct = TestContext.Current.CancellationToken;
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("ana@example.com", new ScreenRect(20, 40, 150, 16), 1)]);
        byte[]? seen = null;
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Do<ReadOnlyMemory<byte>>(png => seen = png.ToArray()), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Array.Empty<DetectedElement>());
        IElementDetector? given = null;
        // The model lists the elements only with "ModelList"; by default the window is read with OCR, which sends nothing.
        var values = WithGemini(ValidConfig);
        values["Vision:Reading"] = "ModelList";
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        using var provider = new ServiceCollection().AddVeraApplication(config)
            .AddSingleton(reader)
            .AddKeyedSingleton(profile, model)
            .AddSingleton<Func<IElementDetector, IElementLocator?, double, IAppAdapter>>((detector, _, _) =>
            {
                given = detector;
                throw new InvalidOperationException("Only the detector matters here.");
            })
            .BuildServiceProvider();
        var find = provider.GetRequiredService<Func<string, InteractionMode, FindElementService>>()(profile, InteractionMode.Vision);
        await Should.ThrowAsync<InvalidOperationException>(() => find.FindAsync(1234, "Shop", "OK", ct));

        using var white = new SKBitmap(400, 300);
        white.Erase(SKColors.White);
        using var data = white.Encode(SKEncodedImageFormat.Png, 100);
        await given.ShouldNotBeNull().DetectAsync(data.ToArray(), "Shop", ct);

        using var picture = SKBitmap.Decode(seen);
        picture.GetPixel(100, 41).ShouldBe(covered ? SKColors.Black : SKColors.White);
    }

    [Fact]
    public async Task Pure_vision_adapters_get_a_locator_when_reading_is_ocr()
    {
        var (detector, locator) = await AdapterPartsAsync("local", reading: null, Substitute.For<ITextReader>(), Substitute.For<IElementDetector>(), Substitute.For<IElementLocator>());

        locator.ShouldBeOfType<SecretCoveringLocator>();
        detector.ShouldBeOfType<SecretCoveringDetector>();
    }

    [Fact]
    public async Task Reading_with_a_model_list_keeps_the_model_detector_and_gives_no_locator()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([new DetectedElement("Button", "OK", new ScreenRect(1, 2, 3, 4))]);
        var reader = Substitute.For<ITextReader>();

        var (detector, locator) = await AdapterPartsAsync("local", "ModelList", reader, model, Substitute.For<IElementLocator>());
        var found = await detector.DetectAsync(WhitePng(), "Shop", ct);

        locator.ShouldBeNull();
        found.ShouldHaveSingleItem().Name.ShouldBe("OK");
        await reader.DidNotReceiveWithAnyArgs().ReadAsync(default, ct);
    }

    // With OCR reading, the window's text is read on this computer: the model isn't asked to list anything.
    [Fact]
    public async Task Reading_with_ocr_lists_the_text_without_the_model()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = Substitute.For<IElementDetector>();
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("Save", new ScreenRect(20, 40, 60, 16), 1)]);

        var (detector, _) = await AdapterPartsAsync("local", "Ocr", reader, model, Substitute.For<IElementLocator>());
        var found = await detector.DetectAsync(WhitePng(), "Shop", ct);

        found.ShouldHaveSingleItem().ShouldBe(new DetectedElement(VisionRoles.ReadText, "Save", new ScreenRect(20, 40, 60, 16)));
        await model.DidNotReceiveWithAnyArgs().DetectAsync(default, default!, ct);
    }

    // When the system can't read text, the model lists the elements instead, as before.
    [Fact]
    public async Task Reading_falls_back_to_the_model_when_text_cant_be_read()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([new DetectedElement("Button", "OK", new ScreenRect(1, 2, 3, 4))]);
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<IReadOnlyList<ScreenText>>(new InvalidOperationException("No OCR language is installed.")));

        var (detector, _) = await AdapterPartsAsync("local", "Ocr", reader, model, Substitute.For<IElementLocator>());
        var found = await detector.DetectAsync(WhitePng(), "Shop", ct);

        found.ShouldHaveSingleItem().Name.ShouldBe("OK");
    }

    // Without text recognition the model lists the elements while the locator is still there: a list that came back empty is a failed reading, never a window without text.
    [Fact]
    public async Task Without_a_text_reader_the_models_list_is_marked_as_the_models()
    {
        var ct = TestContext.Current.CancellationToken;
        var model = Substitute.For<IElementDetector>();
        model.DetectAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);

        var (detector, locator) = await AdapterPartsAsync("local", "Ocr", null, model, Substitute.For<IElementLocator>());
        var found = await detector.DetectAsync(WhitePng(), "Shop", ct);

        locator.ShouldNotBeNull();
        found.ShouldBeOfType<ModelListedElements>().ShouldBeEmpty();
    }

    // "Where is X?" sends a picture too: covered for a model elsewhere, sent as it is to one on this computer (#31).
    [Theory]
    [InlineData("gemini", true)]
    [InlineData("local", false)]
    public async Task The_picture_the_locator_sends_is_covered_only_for_a_model_elsewhere(string profile, bool covered)
    {
        var ct = TestContext.Current.CancellationToken;
        var reader = Substitute.For<ITextReader>();
        reader.ReadAsync(Arg.Any<ReadOnlyMemory<byte>>(), Arg.Any<CancellationToken>()).Returns([new ScreenText("ana@example.com", new ScreenRect(20, 40, 150, 16), 1)]);
        byte[]? seen = null;
        var model = Substitute.For<IElementLocator>();
        model.LocateAsync(Arg.Do<LocateQuestion>(q => seen = q.ScreenshotPng.ToArray()), Arg.Any<CancellationToken>()).Returns(new NotThere("Not there."));

        var (_, locator) = await AdapterPartsAsync(profile, null, reader, Substitute.For<IElementDetector>(), model);
        await locator.ShouldNotBeNull().LocateAsync(new LocateQuestion(WhitePng(), "Shop", "OK", LocateCare.Act, [], false), ct);

        using var picture = SKBitmap.Decode(seen);
        picture.GetPixel(100, 41).ShouldBe(covered ? SKColors.Black : SKColors.White);
    }

    // Builds the app with the given reading, a model's detector and locator for the profile, and returns what the screen adapter is made with.
    private static async Task<(IElementDetector Detector, IElementLocator? Locator)> AdapterPartsAsync(
        string profile, string? reading, ITextReader? reader, IElementDetector modelDetector, IElementLocator modelLocator)
    {
        var values = WithGemini(ValidConfig);
        values["Vision:Reading"] = reading;
        values["Vision:Frames:Save"] = "false";
        IElementDetector? detector = null;
        IElementLocator? locator = null;
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection().AddVeraApplication(config);
        if (reader is null)
        {
            // No text recognition on this system.
            foreach (var registered in services.Where(d => d.ServiceType == typeof(ITextReader)).ToList())
            {
                services.Remove(registered);
            }
        }
        else
        {
            services.AddSingleton(reader);
        }

        using var provider = services
            .AddKeyedSingleton(profile, modelDetector)
            .AddKeyedSingleton(profile, modelLocator)
            .AddSingleton<Func<IElementDetector, IElementLocator?, double, IAppAdapter>>((d, l, _) =>
            {
                detector = d;
                locator = l;
                throw new InvalidOperationException("Only the detector and locator matter here.");
            })
            .BuildServiceProvider();
        var find = provider.GetRequiredService<Func<string, InteractionMode, FindElementService>>()(profile, InteractionMode.Vision);
        await Should.ThrowAsync<InvalidOperationException>(() => find.FindAsync(1234, "Shop", "OK", TestContext.Current.CancellationToken));
        return (detector.ShouldNotBeNull(), locator);
    }

    private static byte[] WhitePng()
    {
        using var white = new SKBitmap(400, 300);
        white.Erase(SKColors.White);
        using var data = white.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

#if WINDOWS
    // The input layer runs the RDP checks only when it knows the app under test is Remote Desktop (#158).
    [Fact]
    public void Picking_an_adapter_tells_the_input_layer_the_app_window()
    {
        var guard = Substitute.For<ISessionGuard>();
        var config = new ConfigurationBuilder().AddInMemoryCollection(ValidConfig).Build();
        using var provider = new ServiceCollection().AddVeraApplication(config)
            .AddSingleton(guard)
            .AddSingleton<Func<IAppAdapter>>(() => Substitute.For<IAppAdapter>())
            .BuildServiceProvider();

        provider.GetRequiredService<Func<AppTarget, IAppAdapter>>()(new AppTarget("Remote", AppPlatform.Desktop, "", Window: 4242));

        guard.Received(1).UseAppWindow(4242);
    }

    [Fact]
    public async Task A_vision_find_tells_the_input_layer_the_app_window()
    {
        var guard = Substitute.For<ISessionGuard>();
        var config = new ConfigurationBuilder().AddInMemoryCollection(ValidConfig).Build();
        using var provider = new ServiceCollection().AddVeraApplication(config)
            .AddSingleton(guard)
            .AddKeyedSingleton("local", Substitute.For<IElementDetector>())
            .AddSingleton<Func<IElementDetector, IElementLocator?, double, IAppAdapter>>((_, _, _) => throw new InvalidOperationException("Only the pick matters here."))
            .BuildServiceProvider();
        var find = provider.GetRequiredService<Func<string, InteractionMode, FindElementService>>()("local", InteractionMode.Vision);

        await Should.ThrowAsync<InvalidOperationException>(() => find.FindAsync(1234, "Shop", "OK", TestContext.Current.CancellationToken));

        guard.Received().UseAppWindow(Arg.Any<nint>());
    }
#endif

    private static ServiceProvider Build(Dictionary<string, string?> values)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new ServiceCollection().AddVeraApplication(config).BuildServiceProvider();
    }
}