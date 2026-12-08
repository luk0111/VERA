using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Lab;

/// <summary>Hosts the frame browser and reads the folder again every second, so frames show up while VERA runs.</summary>
public partial class MainWindow : Window
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly FrameBrowserViewModel _browser;
    private readonly DispatcherTimer _timer;

    // For the XAML loader and the IDE previewer.
    public MainWindow()
        : this(new FrameBrowserViewModel("runs/vision"))
    {
    }

    public MainWindow(FrameBrowserViewModel browser)
    {
        _browser = browser;
        DataContext = browser;
        InitializeComponent();
        _timer = new DispatcherTimer(RefreshInterval, DispatcherPriority.Background, (_, _) => _browser.Refresh());
        _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private async void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder with VERA's frames", AllowMultiple = false });
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
        {
            _browser.Folder = path;
        }
    }
}
