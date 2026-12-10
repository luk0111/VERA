using Avalonia.Controls;

namespace Vera.Vision.Viewer.Views;

/// <summary>Frames on the left; on the right the image after each step, or the compare view. DataContext: <see cref="ViewModels.FrameBrowserViewModel"/>.</summary>
public partial class FrameBrowserView : UserControl
{
    public FrameBrowserView() => InitializeComponent();
}
