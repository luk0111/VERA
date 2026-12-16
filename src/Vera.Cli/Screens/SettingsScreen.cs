using Spectre.Console;
using Vera.Application;
using Vera.Core;

namespace Vera.Cli.Screens;

internal static partial class SettingsScreen
{
    private const string GeminiKeyPage = "https://aistudio.google.com/apikey";

    private enum Option
    {
        ChooseModel,
        ConnectApi,
        SaveSecret,

        // Hidden until something uses them: max steps is for the agent (Vera.Agent, not built yet),
        // and Run steps always saves screenshots. Uncomment here, in the menu, the switch and the table to show them again.
        // MaxSteps,
        RiskyActions,
        // Screenshots,
        Back,
    }

    private static string PasswordStore => OperatingSystem.IsMacOS() ? "your Mac's Keychain" : "Windows Credential Manager";

    public static async Task ShowAsync(AppSettings settings, ISecretStore secrets, IApiKeyStore keys, Func<string, ChatSession> newChat, UserSettingsStore saved)
    {
        while (true)
        {
            Ui.ShowHeader(settings);
            Ui.Title("Settings");
            AnsiConsole.Write(CurrentSettingsTable(settings));
            AnsiConsole.WriteLine();

            var option = AnsiConsole.Prompt(
                new SelectionPrompt<Option>()
                    .Title("What do you want to change?")
                    .HighlightStyle(Ui.Highlight)
                    .AddChoices(Enum.GetValues<Option>())
                    .UseConverter(o => o switch
                    {
                        Option.ChooseModel => "Choose the model",
                        Option.ConnectApi => "Connect your API key",
                        Option.SaveSecret => "Save a secret for typing (e.g. a password)",
                        // Option.MaxSteps => "Max steps per test",
                        Option.RiskyActions => "Ask before risky actions",
                        // Option.Screenshots => "Save screenshots",
                        Option.Back => "Back",
                        _ => o.ToString(),
                    }));

            switch (option)
            {
                case Option.ChooseModel:
                    await ChooseModelAsync(settings, keys, newChat, saved);
                    break;
                case Option.ConnectApi:
                    await ConnectApiAsync(settings, keys, newChat);
                    break;
                case Option.SaveSecret:
                    await SaveSecretAsync(settings, secrets);
                    break;
                // case Option.MaxSteps:
                //     settings.MaxStepsPerTest = AnsiConsole.Prompt(
                //         new TextPrompt<int>("Max steps per test:")
                //             .DefaultValue(settings.MaxStepsPerTest)
                //             .Validate(n => n is >= 1 and <= 200
                //                 ? ValidationResult.Success()
                //                 : ValidationResult.Error("[red]Enter a number between 1 and 200.[/]")));
                //     break;
                case Option.RiskyActions:
                    settings.AskBeforeRiskyActions = AnsiConsole.Confirm(
                        "Ask for approval before risky actions (delete, save, submit...)?", settings.AskBeforeRiskyActions);
                    break;
                // case Option.Screenshots:
                //     settings.SaveScreenshots = AnsiConsole.Confirm(
                //         "Save a screenshot for every step?", settings.SaveScreenshots);
                //     break;
                case Option.Back:
                    return;
            }
        }
    }

    /// <summary>Looks up whether the selected model's key is in the store. Reads only whether it exists; the key is not kept.</summary>
    public static async Task RefreshApiKeyStateAsync(AppSettings settings, IApiKeyStore keys)
    {
        if (settings.SelectedModel is not { NeedsApiKey: true } model)
        {
            settings.IsApiKeyConnected = false;
            return;
        }

        try
        {
            settings.IsApiKeyConnected = !string.IsNullOrWhiteSpace(await keys.GetAsync(model.ApiKeyName, CancellationToken.None));
        }
#pragma warning disable CA1031 // A store that can't be read just means "not connected"; the chat explains when it is used.
        catch (Exception)
#pragma warning restore CA1031
        {
            settings.IsApiKeyConnected = false;
        }
    }

    private static Table CurrentSettingsTable(AppSettings settings)
    {
        static string YesNo(bool value) => value ? "[green]Yes[/]" : "[grey]No[/]";

        return new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.Grey)
            .AddColumns("Setting", "Value")
            .AddRow("Model", $"[teal]{Markup.Escape(settings.ModelLabel)}[/]")
            .AddRow("API key", settings.IsLocalModel
                ? "[grey]Not needed (local)[/]"
                : settings.IsApiKeyConnected ? "[green]Connected[/]" : "[yellow]Not connected[/]")
            // .AddRow("Max steps per test", settings.MaxStepsPerTest.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .AddRow("Ask before risky actions", YesNo(settings.AskBeforeRiskyActions));
            // .AddRow("Save screenshots", YesNo(settings.SaveScreenshots));
    }

    private static async Task ChooseModelAsync(AppSettings settings, IApiKeyStore keys, Func<string, ChatSession> newChat, UserSettingsStore saved)
    {
        var choices = settings.ConfiguredModels.Select(m => new ModelChoice(m, null))
            .Concat(AppSettings.UpcomingModels.Select(name => new ModelChoice(null, name)))
            .ToList();

        var choice = AnsiConsole.Prompt(
            new SelectionPrompt<ModelChoice>()
                .Title("Choose the model:")
                .HighlightStyle(Ui.Highlight)
                .AddChoices(choices)
                .AddChoices(ModelChoice.Back)
                .UseConverter(c => c == ModelChoice.Back ? "[grey]Back[/]"
                    : c.Model is { } model ? Markup.Escape(AppSettings.Display(model))
                    : $"{Markup.Escape(c.Upcoming!)} [grey](coming later)[/]"));

        if (choice == ModelChoice.Back)
        {
            return;
        }

        if (choice.Model is not { } chosen)
        {
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(choice.Upcoming!)} is not available yet.[/] Keeping [teal]{Markup.Escape(settings.ModelLabel)}[/].");
            Ui.Pause();
            return;
        }

        if (chosen == settings.SelectedModel)
        {
            return;
        }

        settings.SelectedModel = chosen;
        await RefreshApiKeyStateAsync(settings, keys);
        await saved.SaveAsync(await saved.LoadAsync(CancellationToken.None) with { SelectedProfile = chosen.ProfileName }, CancellationToken.None);
        await Ui.CheckModelAsync(settings, newChat(chosen.ProfileName));
    }

    private static async Task ConnectApiAsync(AppSettings settings, IApiKeyStore keys, Func<string, ChatSession> newChat)
    {
        if (settings.SelectedModel is not { NeedsApiKey: true } model)
        {
            AnsiConsole.MarkupLine("The selected model runs locally and needs no API key. Choose a hosted model first.");
            Ui.Pause();
            return;
        }

        if (string.Equals(model.Provider, "Gemini", StringComparison.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine($"Create a free key at [link]{GeminiKeyPage}[/] (Google AI Studio; keep billing off to stay on the free tier).");
        }

        var key = AnsiConsole.Prompt(
            new TextPrompt<string>($"Paste your [teal]{Markup.Escape(model.DisplayName)}[/] API key [grey](empty to go back)[/]:")
                .Secret()
                .AllowEmpty());
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        try
        {
            await keys.SetAsync(model.ApiKeyName, key.Trim(), CancellationToken.None);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(e.Message)}[/]");
            Ui.Pause();
            return;
        }

        settings.IsApiKeyConnected = true;
        AnsiConsole.MarkupLine($"[green]API key saved to {PasswordStore}.[/] [grey]It stays there for the next runs.[/]");
        await Ui.CheckModelAsync(settings, newChat(model.ProfileName));
        if (settings.ConnectionState != ConnectionState.Connected)
        {
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(settings.ConnectionDetail)}[/]");
        }

        Ui.Pause();
    }

    // A secret a step types with {{secret:name}}, e.g. a test account's password. It's saved like the API keys.
    private static async Task SaveSecretAsync(AppSettings settings, ISecretStore secrets)
    {
        AnsiConsole.MarkupLine(Markup.Escape("A step types a saved secret with \"{{secret:name}}\", e.g. type \"{{secret:portal-password}}\" into the password field."));
        AnsiConsole.MarkupLine("[grey]VERA fills it in only when typing. The steps and logs show only the placeholder. Type secrets into password fields, so they stay hidden on screen too.[/]");
        AnsiConsole.WriteLine();

        var keyNames = settings.ConfiguredModels
            .Where(m => !string.IsNullOrWhiteSpace(m.ApiKeyName))
            .Select(m => m.ApiKeyName!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = AnsiConsole.Prompt(
            new TextPrompt<string>("Secret name [grey](letters, digits, _ . -; empty to go back)[/]:")
                .AllowEmpty()
                .Validate(n => n.Trim() switch
                {
                    { Length: 0 } => ValidationResult.Success(),
                    var trimmed when !SecretName().IsMatch(trimmed) => ValidationResult.Error("[red]Use only letters, digits, _ . and -, e.g. portal-password.[/]"),
                    var trimmed when keyNames.Contains(trimmed) => ValidationResult.Error("[red]That name holds a model's API key. Pick another name.[/]"),
                    _ => ValidationResult.Success(),
                })).Trim();
        if (name.Length == 0)
        {
            return;
        }

        var value = AnsiConsole.Prompt(
            new TextPrompt<string>($"Value of [teal]{Markup.Escape(name)}[/] [grey](empty to go back)[/]:")
                .Secret()
                .AllowEmpty());
        if (value.Length == 0)
        {
            return;
        }

        try
        {
            await secrets.SetAsync(name, value, CancellationToken.None);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            AnsiConsole.MarkupLine($"[yellow]{Markup.Escape(e.Message)}[/]");
            Ui.Pause();
            return;
        }

        AnsiConsole.MarkupLine($"[green]Saved {Markup.Escape(name)} to {PasswordStore}.[/] " +
            Markup.Escape($"Use it in a step as \"{{{{secret:{name}}}}}\"."));
        Ui.Pause();
    }

    // The characters a {{secret:name}} placeholder allows (see SecretPlaceholder in Vera.Core).
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z0-9_.\-]+$")]
    private static partial System.Text.RegularExpressions.Regex SecretName();

    // Either a configured model or the name of one that comes later; neither is the Back entry.
    private sealed record ModelChoice(ConfiguredModel? Model, string? Upcoming)
    {
        public static ModelChoice Back { get; } = new(null, null);
    }
}
