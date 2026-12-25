using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

using Vera.Desktop.Services;
using Vera.Desktop.ViewModels;
using Vera.Desktop.Views;
using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop;

public partial class App : Avalonia.Application
{
    /// <summary>Set by <c>Program</c> before the window opens; null in the IDE's preview.</summary>
    internal static VeraService? Vera { get; set; }

    /// <summary>Why VERA can't start, e.g. a mistake in appsettings.json.</summary>
    internal static string? StartProblem { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var theme = new ThemeViewModel(new ThemeSettings(ThemeSettings.DefaultPath));
            RequestedThemeVariant = ThemeVariants.From(theme.Preference); // Before the window shows, so it never flashes the wrong theme.
            theme.PreferenceChanged += (_, _) => RequestedThemeVariant = ThemeVariants.From(theme.Preference);
            if (Vera is { } vera)
            {
                var app = new AppViewModel(vera, theme, action => Dispatcher.UIThread.Post(action));
                var window = new MainWindow(app, vera.PlaceOf, vera.Screen);
                desktop.MainWindow = window;

                // The window is hidden while VERA works in an app, and by a click on the icon; that must not end VERA. Closing it does, also with the icon still there.
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
                if (OperatingSystem.IsMacOS())
                {
                    // Only there the tester can quit without closing the window. On Windows this comes when the computer shuts down or the user signs out.
                    desktop.ShutdownRequested += window.OnShutdownRequested;
                }

                Unwatched.Failed += error =>
                {
                    ErrorLog.Write(ErrorLog.DefaultPath, error);
                    Dispatcher.UIThread.Post(() => _ = app.TellAsync(error));
                };
                Unwatched.Start(app.StartAsync());
            }
            else
            {
                desktop.MainWindow = new ProblemWindow(StartProblem ?? "VERA couldn't start.");
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
