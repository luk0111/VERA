using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using Vera.Vision.Viewer.ViewModels;

namespace Vera.Vision.Viewer.Views;

/// <summary>
/// The processed image twice, on top of each other: the top copy has the boundaries and is cut off at the slider,
/// so moving the slider wipes between the two. DataContext: <see cref="FrameViewModel"/>.
/// </summary>
public partial class CompareView : UserControl
{
    private FrameViewModel? _frame;

    public CompareView()
    {
        InitializeComponent();
        Surface.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty)
            {
                UpdateClip();
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        if (_frame is not null)
        {
            _frame.PropertyChanged -= OnFrameChanged;
        }

        _frame = DataContext as FrameViewModel;
        if (_frame is not null)
        {
            _frame.PropertyChanged += OnFrameChanged;
        }

        UpdateClip();
        base.OnDataContextChanged(e);
    }

    private void OnFrameChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FrameViewModel.CompareSplit))
        {
            UpdateClip();
        }
    }

    private void UpdateClip()
    {
        var size = Surface.Bounds.Size;
        var split = _frame?.CompareSplit ?? 0.5;
        Overlay.Clip = new RectangleGeometry(new Rect(0, 0, size.Width * split, size.Height));
        SplitLine.Margin = new Thickness(Math.Max(0, (size.Width * split) - (SplitLine.Width / 2)), 0, 0, 0);
    }
}
