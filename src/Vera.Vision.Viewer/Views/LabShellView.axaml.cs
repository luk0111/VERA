using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Viewer.Views;

/// <summary>
/// The top bar (title, live label, folder, theme switch) over the frame browser. Applies the theme to the app when it changes,
/// and handles Ctrl+O (open folder), Ctrl+1 (Stages) and Ctrl+2 (Compare). DataContext: <see cref="LabShellViewModel"/>.
/// </summary>
public partial class LabShellView : UserControl
{
    private ThemeViewModel? _theme;

    public LabShellView() => InitializeComponent();

    /// <summary>The user wants to pick another folder; the window shows its folder picker.</summary>
    public event EventHandler? OpenFolderRequested;

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_theme is not null)
        {
            _theme.PreferenceChanged -= OnThemeChanged;
        }

        _theme = (DataContext as LabShellViewModel)?.Theme;
        if (_theme is not null)
        {
            _theme.PreferenceChanged += OnThemeChanged;
            Apply(_theme.Preference);
        }

        base.OnDataContextChanged(e);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top)
        {
            // On the window, so the keys work wherever the focus is.
            top.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        TopLevel.GetTopLevel(this)?.RemoveHandler(KeyDownEvent, OnKeyDown);
        base.OnDetachedFromVisualTree(e);
    }

    private static void Apply(ThemePreference preference)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = ThemeVariants.From(preference);
        }
    }

    private void OnThemeChanged(object? sender, EventArgs e) => Apply(_theme!.Preference);

    private void OnOpenFolder(object? sender, RoutedEventArgs e) => OpenFolderRequested?.Invoke(this, EventArgs.Empty);

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Control || DataContext is not LabShellViewModel shell)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.O:
                OpenFolderRequested?.Invoke(this, EventArgs.Empty);
                break;
            case Key.D1 or Key.NumPad1:
                shell.Browser.Mode = ViewMode.Stages;
                break;
            case Key.D2 or Key.NumPad2:
                shell.Browser.Mode = ViewMode.Compare;
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
