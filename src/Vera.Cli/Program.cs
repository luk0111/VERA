using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Vera.Adapters.Desktop;
using Vera.Application;
using Vera.Cli;
using Vera.Cli.Screens;
using Vera.Core;
using Vera.Llm;

ServiceProvider provider;
try
{
    var config = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: false)
        // Each tester's own overrides (e.g. another local model). Ignored by git.
        .AddJsonFile("appsettings.Local.json", optional: true)
        .Build();
    provider = new ServiceCollection().AddVeraApplication(config).BuildServiceProvider();
}
catch (Exception e) when (e is VeraConfigurationException or FileNotFoundException or InvalidDataException)
{
    var message = e switch
    {
        FileNotFoundException => $"appsettings.json was not found in {AppContext.BaseDirectory}",
        // The message names the file (appsettings.json or appsettings.Local.json); the inner one says what is wrong.
        InvalidDataException => $"{e.Message} {e.InnerException?.Message}".TrimEnd(),
        _ => e.Message,
    };
    AnsiConsole.MarkupLine($"[red]Configuration error:[/] {Markup.Escape(message)}");
    return 1;
}

await using var services = provider;
var models = services.GetRequiredService<IReadOnlyList<ConfiguredModel>>();
using var userSettings = new UserSettingsStore(UserSettingsStore.DefaultPath);
var savedProfile = (await userSettings.LoadAsync(CancellationToken.None)).SelectedProfile;
var settings = new AppSettings
{
    ConfiguredModels = models,
    Rules = services.GetRequiredService<RiskRules>(),
    Privacy = new PrivacySettings(services.GetRequiredService<PrivacyChoices>(), services.GetRequiredService<PrivacyChoice>()),
    SelectedModel = models.FirstOrDefault(m => m.ProfileName == savedProfile) ?? models[0],
    Notices = services.GetRequiredService<TesterNotices>(),
};
var secrets = services.GetRequiredService<ISecretStore>();
var keys = services.GetRequiredService<IApiKeyStore>();
var newChat = services.GetRequiredService<Func<string, ChatSession>>();
var newReader = services.GetRequiredService<Func<string, InteractionMode, ChatAppContextReader>>();
var frames = services.GetRequiredService<VisionFrames>();
var newFind = services.GetRequiredService<Func<string, InteractionMode, FindElementService>>();
var newPreview = services.GetRequiredService<Func<string, InteractionMode, VisionPreviewService>>();
var newSteps = services.GetRequiredService<Func<string, InteractionMode, StepRunner>>();
var runningApps = services.GetRequiredService<IRunningAppSource>();
var stepFiles = services.GetRequiredService<StepFileStore>();
// On Windows and macOS.
var recordSteps = services.GetService<Func<AppTarget, CancellationToken, IAsyncEnumerable<RecordedAction>>>();
await SettingsScreen.RefreshApiKeyStateAsync(settings, keys);
await Ui.CheckModelAsync(settings, newChat(settings.SelectedModel.ProfileName));

while (true)
{
    Ui.ShowHeader(settings);

    var choice = AnsiConsole.Prompt(
        new SelectionPrompt<MainMenuOption>()
            .Title("What do you want to do?")
            .HighlightStyle(Ui.Highlight)
            .AddChoices(Enum.GetValues<MainMenuOption>())
            .UseConverter(option => option switch
            {
                MainMenuOption.StartTesting => "Start testing an app",
                MainMenuOption.Settings => "Settings",
                MainMenuOption.Exit => "Exit",
                _ => option.ToString(),
            }));

    // Every app option needs the model; check it first so a broken setup never switches to the app's window.
    var title = choice switch
    {
        MainMenuOption.StartTesting => "Start testing an app",
        _ => null,
    };
    if (title is not null && !await Ui.EnsureModelReadyAsync(settings, () => newChat(settings.SelectedModel!.ProfileName), title))
    {
        continue;
    }

    switch (choice)
    {
        case MainMenuOption.StartTesting:
            await StartTestScreen.ShowAsync(
                settings, runningApps, () => newChat(settings.SelectedModel!.ProfileName), mode => newReader(settings.SelectedModel!.ProfileName, mode),
                mode => newFind(settings.SelectedModel!.ProfileName, mode), mode => newSteps(settings.SelectedModel!.ProfileName, mode),
                mode => newPreview(settings.SelectedModel!.ProfileName, mode), stepFiles, frames, VisionLabLauncher.Create(), recordSteps);
            break;
        case MainMenuOption.Settings:
            await SettingsScreen.ShowAsync(settings, secrets, keys, newChat, userSettings);
            break;
        case MainMenuOption.Exit:
            AnsiConsole.MarkupLine("[grey]Booted off.[/]");
            return 0;
    }
}

internal enum MainMenuOption
{
    StartTesting,
    Settings,
    Exit,
}
