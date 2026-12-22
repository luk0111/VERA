using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

/// <summary>
/// Without details only the step VERA is on, with them all steps and the picture: side by side in a wide window, one under the other in the
/// narrow one beside the app.
/// </summary>
public partial class RunView : UserControl
{
    private const double Wide = 640;

    // About a closed step: what comes before and after the running one shows a little too.
    private const double Around = 34;

    private RunViewModel? _run;
    private StepLine? _last;

    public RunView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= Wide);
        Alone.SizeChanged += (_, _) => Alone.BringIntoView(); // Long texts can take more than there is room for.
        Arrange(wide: false);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_run is not null)
        {
            _run.PropertyChanged -= OnRunChanged;
        }

        _run = DataContext as RunViewModel;
        _last = _run?.Current;
        if (_run is not null)
        {
            _run.PropertyChanged += OnRunChanged;
        }
    }

    private void OnRunChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(RunViewModel.Current):
                // Not while the tester has scrolled away to look at something.
                if (_last is null || IsInView(_last))
                {
                    ShowRunning();
                }

                _last = _run?.Current;
                break;
            case nameof(RunViewModel.ShowsDetails):
                ShowRunning();
                break;
        }
    }

    // Once it is open and the one before it closed.
    private void ShowRunning() => Dispatcher.UIThread.Post(
        () =>
        {
            if (_run is { ShowsDetails: true, Current: { } step } && StepList.ContainerFromItem(step) is { } line)
            {
                line.BringIntoView(new Rect(line.Bounds.Size).Inflate(new Thickness(0, Around)));
            }
        },
        DispatcherPriority.Loaded);

    private bool IsInView(StepLine step) =>
        StepList.ContainerFromItem(step) is { } line && line.TranslatePoint(default, Page) is { } top
        && top.Y < Page.Viewport.Height && top.Y + line.Bounds.Height > 0;

    private void Arrange(bool wide)
    {
        Doing.ColumnDefinitions = ColumnDefinitions.Parse(wide ? "2*,24,3*" : "*");
        Doing.RowDefinitions = RowDefinitions.Parse(wide ? "Auto" : "Auto,Auto");
        Grid.SetColumn(Sees, wide ? 2 : 0);
        Grid.SetRow(Sees, wide ? 0 : 1);
    }
}
