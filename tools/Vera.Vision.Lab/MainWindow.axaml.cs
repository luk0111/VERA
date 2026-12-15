using Avalonia.Platform.Storage;
using Avalonia.Threading;

using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Lab;

/// <summary>Hosts the Lab and reads the folder again every second, so frames show up while VERA runs.</summary>
public partial class MainWindow : Avalonia.Controls.Window
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly LabShellViewModel _shell;
    private readonly DispatcherTimer _timer;

    // For the XAML loader and the IDE previewer.
    public MainWindow()
        : this(new LabShellViewModel(new FrameBrowserViewModel("runs/vision"), new ThemeViewModel(new ThemeSettings(ThemeSettings.DefaultPath))))
    {
    }

    public MainWindow(LabShellViewModel shell)
    {
        _shell = shell;
        DataContext = shell;
        InitializeComponent();
        Shell.OpenFolderRequested += OnOpenFolder;
        _timer = new DispatcherTimer(RefreshInterval, DispatcherPriority.Background, (_, _) => _shell.Browser.Refresh());
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private async void OnOpenFolder(object? sender, EventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder with VERA's frames", AllowMultiple = false });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
        {
            _shell.Browser.Folder = path;
        }
    }
}
