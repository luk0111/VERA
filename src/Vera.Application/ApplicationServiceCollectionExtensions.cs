using System.ComponentModel.DataAnnotations;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

#if WINDOWS
using Vera.Adapters.Desktop;
using Vera.Input;
using Vera.Input.Session;
using Vera.Secrets;
#else
using Vera.Adapters.Desktop;
using Vera.Adapters.Mac;
#endif
using Vera.Core;
using Vera.Files;
using Vera.Knowledge;
using Vera.Llm;
using Vera.Vision;
using Vera.Vision.Detection;
using Vera.Vision.Frames;

namespace Vera.Application;

public static partial class ApplicationServiceCollectionExtensions
{
    /// <summary>
    /// Reads every model profile from <c>Llm:Profiles</c> in config and registers each through <see cref="LlmServiceCollectionExtensions.AddVeraLlm"/>,
    /// keyed by its name; <c>Llm:DefaultProfile</c> is also registered without a key.
    /// Registers <see cref="ChatSession"/> as transient for the default profile, a <see cref="Func{T, TResult}"/> that creates one for any profile name,
    /// and the list of <see cref="ConfiguredModel"/>s (default first).
    /// Reads the <c>Files</c> section (limits for <c>/file</c>) through <see cref="FilesServiceCollectionExtensions.AddVeraFiles"/>.
    /// Models that don't run on this computer get the app's text only after personal data is hidden, including the words in <c>Privacy:HideWords</c>.
    /// Also registers the secret store (Windows Credential Manager on Windows, environment variables elsewhere), the screen and app adapter for this system
    /// (on Windows, the screen reads <c>VeraInput</c> in config) and <see cref="FindElementService"/> (transient for the default profile, plus a
    /// <see cref="Func{T, TResult}"/> that creates one for any profile name), which saves its screenshots under <c>runs/find</c>,
    /// and <see cref="StepRunner"/> (the same way as Find: the model finds each element), which saves its screenshots under <c>runs/steps</c>.
    /// Reads the <c>Safety</c> section into the <see cref="RiskRules"/> runs and Find use, also registered for the console app.
    /// Pure Computer Vision reads a window as <c>Vision:Reading</c> says (OCR by default, or <c>ModelList</c>), and with OCR asks the model "where is X?", zooming on boxes under <c>Vision:Locate:ZoomBelow</c> pixels;
    /// the chat's list of everything on the screen still comes from the model. When OCR can't run, the tester is told through <see cref="TesterNotices"/>.
    /// On Windows every adapter pick tells the input layer the app window, so the RDP checks run when the app is Remote Desktop (#158).
    /// </summary>
    /// <exception cref="VeraConfigurationException">The <c>Llm</c> section or a profile is missing or invalid, or the <c>Files</c> or <c>Safety</c> section is invalid.</exception>
    public static IServiceCollection AddVeraApplication(this IServiceCollection services, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(config);

        var (profiles, defaultName) = ReadProfiles(config);

        // Personal, so it belongs in the git-ignored appsettings.Local.json, e.g. { "Privacy": { "HideWords": [ "Alex", "alex123" ] } }.
        // Labels are the company's words before a private value, so they go in appsettings.json: { "Privacy": { "Labels": [ "cod client" ] } } (#31).
        var hideWords = new HideWordCollection(config.GetSection("Privacy:HideWords").Get<string[]>() ?? [], config.GetSection("Privacy:Labels").Get<string[]>() ?? []);
        var allowUncovered = ReadAllowUncovered(config);
        var reading = VisionSettings.ReadReading(config);
        var zoomBelow = VisionSettings.ReadZoomBelow(config);

#if WINDOWS
        services.AddVeraSecrets();
#else
        // One store for both, as on Windows.
        if (OperatingSystem.IsMacOS())
        {
            services.AddSingleton<ISecretStore>(new MacKeychainSecretStore());
        }
        else
        {
            services.AddSingleton<ISecretStore>(new EnvironmentSecretStore());
        }

        services.AddSingleton(sp => (IApiKeyStore)sp.GetRequiredService<ISecretStore>());
#endif

        foreach (var profile in profiles)
        {
            try
            {
                services.AddVeraLlm(profile, asDefault: profile.Name == defaultName, hideWords, zoomBelow);
            }
            catch (Exception e) when (e is NotSupportedException or ArgumentException)
            {
                throw new VeraConfigurationException($"Model profile '{profile.Name}': {e.Message}", e);
            }
        }

        var defaultProfile = profiles[0];
        services.AddSingleton(new LocalModelInfo(defaultProfile.DisplayName, defaultProfile.Model));
        services.AddSingleton<IReadOnlyList<ConfiguredModel>>(profiles
            .Select(p => new ConfiguredModel(p.Name, p.Provider, p.DisplayName, p.Model, !string.IsNullOrWhiteSpace(p.ApiKeyName), p.ApiKeyName))
            .ToList());
        // Every model call sends the screenshot through these steps and saves what it sent (#104).
        services.AddSingleton(VisionSettings.ReadPipeline(config));
        services.AddSingleton(VisionSettings.ReadFrames(config, TimeProvider.System));
        services.AddSingleton(VisionSettings.ReadFramesLocation(config));
        CheckFilesSection(config);
        services.AddVeraFiles(config);
        string[] apiKeyNames = [.. profiles.Select(p => p.ApiKeyName).Where(n => !string.IsNullOrWhiteSpace(n))];
        var rules = RiskRules.FromConfig(config);
        services.AddSingleton(rules);
        services.AddTransient<ChatSession>();
        services.AddSingleton<Func<string, ChatSession>>(sp => name => new ChatSession(
            sp.GetRequiredKeyedService<IChatClient>(name),
            sp.GetRequiredKeyedService<LlmProfile>(name),
            sp.GetRequiredKeyedService<IConnectionChecker>(name),
            sp.GetRequiredService<IFileReader>(),
            hideWords));
        services.AddLogging();
#if WINDOWS
        services.AddVeraInput(config);
        services.AddVeraDesktopAdapter();
        services.AddVeraScreenAdapter();
        services.AddSingleton<IRunningAppSource, WindowsRunningApps>();
        services.AddSingleton<IFrontWindow, WindowsFrontWindow>();
#else
        services.AddVeraMacAdapter();
        services.AddVeraMacScreenAdapter();
#endif
        services.AddSingleton<SecretTrail>();
        services.AddSingleton(new ModelBusy(TimeProvider.System));
        services.AddSingleton<TesterNotices>();
        services.AddSingleton<PrivacyChoice>();
        services.AddSingleton(hideWords);
        services.AddSingleton(new PrivacyChoices(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VERA", "privacy.json"), allowUncovered));
        services.AddSingleton(sp => AdapterChooser.Create(sp.GetRequiredService<Func<IAppAdapter>>(), picked: TellInput(sp)));
        services.AddTransient(sp => new ChatAppContextReader(
            sp.GetRequiredService<Func<AppTarget, IAppAdapter>>(), sp.GetRequiredService<IRunningAppSource>(), sp.GetRequiredService<IFrontWindow>(), sp.GetRequiredService<SecretTrail>(),
            sp.GetService<ITextReader>(), pictures: sp.GetService<IPictureFinder>()));
        services.AddTransient(sp => new VisionPreviewService(
            sp.GetRequiredService<Func<AppTarget, IAppAdapter>>(), sp.GetRequiredService<ImagePipeline>(), sp.GetRequiredService<IFrameSink>(),
            sp.GetRequiredService<LlmProfile>().MaxElements, sp.GetRequiredService<IFrontWindow>(), sp.GetRequiredService<SecretTrail>(),
            sp.GetRequiredService<LlmProfile>().RunsOnThisComputer ? null : hideWords, sp.GetService<ITextReader>(), privacy: sp.GetRequiredService<PrivacyChoice>(), pictures: sp.GetService<IPictureFinder>()));
        var reuseThreshold = VisionSettings.ReadReuseThreshold(config);
        services.AddSingleton<Func<string, InteractionMode, VisionPreviewService>>(sp => (name, mode) => new VisionPreviewService(
            ChooserFor(sp, name, reuseThreshold, reading), sp.GetRequiredService<ImagePipeline>(), sp.GetRequiredService<IFrameSink>(),
            sp.GetRequiredKeyedService<LlmProfile>(name).MaxElements, sp.GetRequiredService<IFrontWindow>(), sp.GetRequiredService<SecretTrail>(),
            sp.GetRequiredKeyedService<LlmProfile>(name).RunsOnThisComputer ? null : hideWords, sp.GetService<ITextReader>(), mode, sp.GetRequiredService<PrivacyChoice>(), pictures: sp.GetService<IPictureFinder>()));
        services.AddTransient(sp => new FindElementService(
            sp.GetRequiredService<Func<AppTarget, IAppAdapter>>(), sp.GetRequiredService<ILlmClient>(), Path.Combine("runs", "find"), sp.GetRequiredService<IFrontWindow>(), sp.GetRequiredService<SecretTrail>(),
            sp.GetService<ITextReader>(), sp.GetRequiredService<LlmProfile>().RunsOnThisComputer ? null : hideWords, privacy: sp.GetRequiredService<PrivacyChoice>(), pictures: sp.GetService<IPictureFinder>(), knowledge: UiKnowledge.Default,
            rules: rules));
        services.AddSingleton<Func<string, InteractionMode, FindElementService>>(sp => (name, mode) => new FindElementService(
            ChooserFor(sp, name, reuseThreshold, reading), sp.GetRequiredKeyedService<ILlmClient>(name), Path.Combine("runs", "find"), sp.GetRequiredService<IFrontWindow>(), sp.GetRequiredService<SecretTrail>(),
            sp.GetService<ITextReader>(), sp.GetRequiredKeyedService<LlmProfile>(name).RunsOnThisComputer ? null : hideWords, mode, sp.GetRequiredService<PrivacyChoice>(), pictures: sp.GetService<IPictureFinder>(), knowledge: UiKnowledge.Default,
            rules: rules));
        services.AddTransient(sp => new StepRunner(
            sp.GetRequiredService<Func<AppTarget, IAppAdapter>>(), sp.GetRequiredService<ILlmClient>(), sp.GetRequiredService<ISecretStore>(),
            Path.Combine("runs", "steps"), StepRunner.DefaultPause, front: sp.GetRequiredService<IFrontWindow>(), apiKeyNames: apiKeyNames,
            trail: sp.GetRequiredService<SecretTrail>(), rules: rules, textReader: sp.GetService<ITextReader>(), memoryDirectory: "memory",
            hideWords: sp.GetRequiredService<LlmProfile>().RunsOnThisComputer ? null : hideWords, privacy: sp.GetRequiredService<PrivacyChoice>(), pictures: sp.GetService<IPictureFinder>(),
            busy: sp.GetRequiredService<ModelBusy>(), knowledge: UiKnowledge.Default));
        services.AddSingleton<Func<string, InteractionMode, StepRunner>>(sp => (name, mode) => new StepRunner(
            ChooserFor(sp, name, reuseThreshold, reading), sp.GetRequiredKeyedService<ILlmClient>(name), sp.GetRequiredService<ISecretStore>(),
            Path.Combine("runs", "steps"), StepRunner.DefaultPause, mode == InteractionMode.Vision ? StepRunner.VisionWait : null,
            front: sp.GetRequiredService<IFrontWindow>(), apiKeyNames: apiKeyNames, trail: sp.GetRequiredService<SecretTrail>(), rules: rules,
            textReader: sp.GetService<ITextReader>(), memoryDirectory: "memory",
            hideWords: sp.GetRequiredKeyedService<LlmProfile>(name).RunsOnThisComputer ? null : hideWords, mode: mode, privacy: sp.GetRequiredService<PrivacyChoice>(), pictures: sp.GetService<IPictureFinder>(),
            busy: sp.GetRequiredService<ModelBusy>(), knowledge: UiKnowledge.Default));

        // Where the app's window is, so VERA's own window can stay beside it: in pixels on Windows, in points on a Mac.
#if WINDOWS
        services.AddSingleton<Func<RunningAppInfo, ScreenRect?>>(app => WindowsRunningApps.PlaceOf(app.Window));
#else
        services.AddSingleton<Func<RunningAppInfo, ScreenRect?>>(app => MacRunningApps.PlaceOf(app.ProcessId));
#endif
        services.AddSingleton<Func<ConfiguredModel, InteractionMode, RunningAppInfo, ITestSession>>(sp => (model, mode, app) => new TestSession(
            sp.GetRequiredService<Func<string, ChatSession>>()(model.ProfileName),
            sp.GetRequiredService<Func<string, InteractionMode, ChatAppContextReader>>()(model.ProfileName, mode),
            sp.GetRequiredService<Func<string, InteractionMode, StepRunner>>()(model.ProfileName, mode), app, model, apiKeyNames, rules, UiKnowledge.Default));
        services.AddSingleton<Func<string, InteractionMode, ChatAppContextReader>>(sp =>
        {
            var forget = ForgetReadings(sp);
            string? lastProfile = null;
            return (name, mode) =>
            {
                // Each chat starts with a new reader. Readings kept for unchanged windows came from the model that made them, so another model starts afresh.
                if (lastProfile is not null && lastProfile != name)
                {
                    forget?.Invoke();
                }

                lastProfile = name;
                return new ChatAppContextReader(
                    ChooserFor(sp, name, reuseThreshold, reading), sp.GetRequiredService<IRunningAppSource>(), sp.GetRequiredService<IFrontWindow>(), sp.GetRequiredService<SecretTrail>(),
                    sp.GetService<ITextReader>(), mode, forget, sp.GetService<IPictureFinder>(),
                    processId => new SecretCoveringDetector(DetectorFor(sp, name), sp.GetRequiredService<SecretTrail>(), processId));
            };
        });
        services.AddSingleton(new StepFileStore("steps"));
        return services;
    }

    // Drops the elements Pure Computer Vision keeps for unchanged windows; null where there is no screen adapter.
    private static Action? ForgetReadings(IServiceProvider sp) =>
        sp.GetService<VisionReadingCache>() is { } cache ? cache.Forget : null;

    // The adapter chooser for one model profile: the screen adapter (Windows and macOS) reads with OCR, or with that profile's model for ModelList,
    // and with OCR finds each element by asking that profile's model "where is X?". No screen adapter registered means null.
    // The detector and the locator see the app's picture with the fields a secret was typed into painted over.
    private static Func<AppTarget, IAppAdapter> ChooserFor(IServiceProvider sp, string profile, double reuseThreshold, VisionReading reading)
    {
        var screen = sp.GetService<Func<IElementDetector, IElementLocator?, double, IAppAdapter>>();
        var thisSystem = sp.GetRequiredService<Func<IAppAdapter>>();
        return target => AdapterChooser.Create(
            thisSystem,
            screen is null ? null : () => ScreenAdapterFor(sp, screen, profile, target?.ProcessId ?? 0, reuseThreshold, reading),
            TellInput(sp))(target);
    }

    // Tells the input layer the app window, so it runs the RDP checks when the app is Remote Desktop (#158). macOS has no RDP checks.
    private static Action<AppTarget>? TellInput(IServiceProvider sp)
    {
#if WINDOWS
        var guard = sp.GetRequiredService<ISessionGuard>();
        return target => guard.UseAppWindow(target.Window);
#else
        return null;
#endif
    }

    // With OCR the detector reads with text recognition and the locator asks the model; with ModelList the model lists the elements, as before, and there is no locator.
    private static IAppAdapter ScreenAdapterFor(
        IServiceProvider sp, Func<IElementDetector, IElementLocator?, double, IAppAdapter> screen, string profile, int processId, double reuseThreshold, VisionReading reading)
    {
        var trail = sp.GetRequiredService<SecretTrail>();
        return reading == VisionReading.Ocr
            ? screen(
                new SecretCoveringDetector(ReaderFor(sp, profile), trail, processId),
                new SecretCoveringLocator(LocatorFor(sp, profile), trail, processId),
                reuseThreshold)
            : screen(new SecretCoveringDetector(DetectorFor(sp, profile), trail, processId), null, reuseThreshold);
    }

    // Reads the window with the system's text recognition; when it can't read text, the profile's model lists the elements, as with ModelList.
    // No text reader registered reads like ModelList too. Either way the model's list is marked as such: the locator is still there, and an empty list is a failed reading.
    private static IElementDetector ReaderFor(IServiceProvider sp, string profile)
    {
        var model = DetectorFor(sp, profile);
        if (sp.GetService<ITextReader>() is not { } reader)
        {
            return new ModelListingDetector(model);
        }

        var logger = sp.GetService<ILoggerFactory>()?.CreateLogger(typeof(OcrElementDetector)) ?? NullLogger.Instance;
        var notices = sp.GetService<TesterNotices>();
        return new OcrUnavailableFallbackDetector(
            new OcrElementDetector(reader, sp.GetService<IFrameSink>() ?? NullFrameSink.Instance), model, why =>
            {
                LogOcrUnavailable(logger, why);

                // The console app has no logging provider: the tester reads it on the screen.
                notices?.Tell($"Text can't be read on this computer, so the model lists the elements instead: {why}");
            });
    }

    // "Where is X?" goes to the profile's model; the picture is covered like the detector's (see DetectorFor).
    private static IElementLocator LocatorFor(IServiceProvider sp, string profile)
    {
        var model = sp.GetRequiredKeyedService<IElementLocator>(profile);
        return sp.GetRequiredKeyedService<LlmProfile>(profile).RunsOnThisComputer
            ? model
            : new PrivacyCoveringLocator(
                model, sp.GetRequiredService<PrivacyChoice>(),
                new CoverTools(sp.GetRequiredService<HideWordCollection>(), sp.GetService<ITextReader>(), sp.GetService<IPictureFinder>()));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Text can't be read on this computer, so the model lists the elements instead: {Why}")]
    private static partial void LogOcrUnavailable(ILogger logger, string why);

    // The company's lock: { "Privacy": { "AllowUncovered": false } } keeps private text covered, whatever a tester ticks.
    private static bool ReadAllowUncovered(IConfiguration config) => config["Privacy:AllowUncovered"] switch
    {
        null or "" => true,
        var text when bool.TryParse(text, out var allowed) => allowed,
        var text => throw new VeraConfigurationException($"'Privacy:AllowUncovered' in appsettings.json must be true or false, not '{text}'."),
    };

    // Typed secrets are painted over first, on every model's picture; what the tester ticked, only for a model that doesn't run on this computer.
    private static IElementDetector DetectorFor(IServiceProvider sp, string profile)
    {
        var model = sp.GetRequiredKeyedService<IElementDetector>(profile);
        return sp.GetRequiredKeyedService<LlmProfile>(profile).RunsOnThisComputer
            ? model
            : new PrivacyCoveringDetector(
                model, sp.GetRequiredService<PrivacyChoice>(),
                new CoverTools(sp.GetRequiredService<HideWordCollection>(), sp.GetService<ITextReader>(), sp.GetService<IPictureFinder>()));
    }

    // The console app has no host, so the options are not checked at start. Check the Files section here to report a mistake in it as a configuration error.
    private static void CheckFilesSection(IConfiguration config)
    {
        var options = new FileAccessOptions();
        try
        {
            config.GetSection(FileAccessOptions.SectionName).Bind(options, binder => binder.ErrorOnUnknownConfiguration = true);
        }
        catch (InvalidOperationException e)
        {
            throw new VeraConfigurationException($"'Files' in appsettings.json: {e.Message}", e);
        }

        var problems = new List<ValidationResult>();
        if (!Validator.TryValidateObject(options, new ValidationContext(options), problems, validateAllProperties: true))
        {
            throw new VeraConfigurationException($"'Files' in appsettings.json: {string.Join(" ", problems.Select(p => p.ErrorMessage))}");
        }
    }

    // Returns every profile, the default one first, then the rest in config order.
    private static (List<LlmProfile> Profiles, string DefaultName) ReadProfiles(IConfiguration config)
    {
        var llm = config.GetSection("Llm");
        if (!llm.Exists())
        {
            throw new VeraConfigurationException("The 'Llm' section is missing from appsettings.json.");
        }

        var defaultName = llm["DefaultProfile"];
        if (string.IsNullOrWhiteSpace(defaultName))
        {
            throw new VeraConfigurationException("'Llm:DefaultProfile' is missing from appsettings.json.");
        }

        if (!llm.GetSection($"Profiles:{defaultName}").Exists())
        {
            throw new VeraConfigurationException($"'Llm:DefaultProfile' is '{defaultName}', but there is no profile 'Llm:Profiles:{defaultName}' in appsettings.json.");
        }

        var profiles = new List<LlmProfile> { ReadProfile(llm.GetSection($"Profiles:{defaultName}"), defaultName) };
        foreach (var section in llm.GetSection("Profiles").GetChildren())
        {
            if (section.Key != defaultName)
            {
                profiles.Add(ReadProfile(section, section.Key));
            }
        }

        return (profiles, defaultName);
    }

    private static LlmProfile ReadProfile(IConfigurationSection section, string name)
    {
        var profile = (section.Get<LlmProfile>() ?? new LlmProfile()) with { Name = name };
        if (string.IsNullOrWhiteSpace(profile.Model))
        {
            throw new VeraConfigurationException($"Model profile '{name}' has no 'Model'.");
        }

        if (!Uri.TryCreate(profile.Endpoint, UriKind.Absolute, out _))
        {
            throw new VeraConfigurationException($"Model profile '{name}' has no valid 'Endpoint' (for example http://localhost:11434).");
        }

        return profile;
    }
}
