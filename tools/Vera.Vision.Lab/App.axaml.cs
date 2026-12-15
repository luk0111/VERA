using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Lab;

public partial class App : Avalonia.Application
{
    /// <summary>Where VERA saves frames by default (<c>Vision:Frames:Folder</c>), relative to the folder it was started from.</summary>
    private const string DefaultFolder = "runs/vision";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var folder = desktop.Args is { Length: > 0 } args ? args[0] : DefaultFolder;
            var theme = new ThemeViewModel(new ThemeSettings(ThemeSettings.DefaultPath));
            RequestedThemeVariant = ThemeVariants.From(theme.Preference); // Before the window shows, so it never flashes the wrong theme.
            desktop.MainWindow = new MainWindow(new LabShellViewModel(new FrameBrowserViewModel(folder), theme));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
