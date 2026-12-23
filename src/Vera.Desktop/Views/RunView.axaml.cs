using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

using Vera.Application;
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
    private StepPartLine? _part;

    public RunView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Arrange(e.NewSize.Width >= Wide);
        Alone.SizeChanged += (_, _) => ShowPart();
        Page.SizeChanged += (_, _) => ShowPart();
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

        // In a row the next test comes in this same view, and the one before was scrolled down to its last step.
        Page.ScrollToHome();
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
            case nameof(RunViewModel.Activity) when PartNow() != _part: // It is said again each second.
                _part = PartNow();
                ShowPart();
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

    // The part VERA is on, or the last one it got to.
    private StepPartLine? PartNow() => _run?.Current?.Parts.LastOrDefault(p => p.State != PartState.Waiting);

    // Long texts can take more than there is room for: then the part VERA is on shows, with a little of what is above it.
    private void ShowPart() => Dispatcher.UIThread.Post(
        () =>
        {
            if (_run is { ShowsCurrent: true } && PartNow() is { } part && Alone.PartList.ContainerFromItem(part) is { } line)
            {
                line.BringIntoView(new Rect(line.Bounds.Size).Inflate(new Thickness(0, Around, 0, 0)));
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
