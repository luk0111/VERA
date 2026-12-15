namespace Vera.Vision.Viewer.ViewModels;

/// <summary>The whole Lab window: the frames, and the theme switch in the top bar.</summary>
public sealed class LabShellViewModel(FrameBrowserViewModel browser, ThemeViewModel theme)
{
    public FrameBrowserViewModel Browser { get; } = browser ?? throw new ArgumentNullException(nameof(browser));

    public ThemeViewModel Theme { get; } = theme ?? throw new ArgumentNullException(nameof(theme));

    /// <summary>The Lab reads the folder again every second; the top bar says so.</summary>
    public bool IsLive { get; } = true;
}
