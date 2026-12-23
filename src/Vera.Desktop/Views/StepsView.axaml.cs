using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Views;

public partial class StepsView : UserControl
{
    private StepsViewModel? _page;

    // The row being dragged by its number, and where it started.
    private (StepRow Row, int From)? _dragged;

    // Where the cursor was in the text of a step moved with the keys.
    private int? _caret;

    public StepsView()
    {
        InitializeComponent();
        // Before the text box, which would take the arrows for itself.
        AddHandler(KeyDownEvent, MoveWithKeys, RoutingStrategies.Tunnel);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Follow(DataContext as StepsViewModel);
    }

    // The page outlives its view: Back leads to it again, in a new one.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as StepsViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    private void Follow(StepsViewModel? page)
    {
        if (_page is not null)
        {
            _page.Focus -= PutCursorIn;
        }

        _page = page;
        if (_page is not null)
        {
            _page.Focus += PutCursorIn;
        }
    }

    // Posted: the row's box is new, and a closing menu gives the keyboard back first.
    private void PutCursorIn(object? sender, StepRow row) => Dispatcher.UIThread.Post(
        () =>
        {
            UpdateLayout();
            if (List.ContainerFromItem(row)?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } box)
            {
                box.Focus();
                box.CaretIndex = _caret ?? box.Text?.Length ?? 0;
                box.BringIntoView();
            }

            _caret = null;
        },
        DispatcherPriority.Background);

    private void MoveWithKeys(object? sender, KeyEventArgs e)
    {
        if (_page is null || e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down)
            || (e.Source as Control)?.DataContext is not StepRow row)
        {
            return;
        }

        e.Handled = true;
        var move = e.Key == Key.Up ? row.UpCommand : row.DownCommand;
        if (move.CanExecute())
        {
            _caret = (e.Source as TextBox)?.CaretIndex;
            move.Execute(null);
        }
    }

    private void StartDrag(object? sender, PointerPressedEventArgs e)
    {
        if (_page is null || (sender as Control)?.DataContext is not StepRow row || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        // Held by the page, not the number: the number is made anew when its row moves.
        e.Pointer.Capture(this);
        _dragged = (row, _page.Steps.IndexOf(row));
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_page is null || _dragged is not var (row, _))
        {
            return;
        }

        // Its place is after every other row whose middle is above the pointer.
        var y = e.GetPosition(this).Y;
        var to = _page.Steps.Count(other => other != row && List.ContainerFromItem(other) is { } line
            && line.TranslatePoint(new Point(0, line.Bounds.Height / 2), this)!.Value.Y < y);
        if (to != _page.Steps.IndexOf(row))
        {
            _page.Drag(row, to);
            UpdateLayout();
            List.ContainerFromItem(row)?.BringIntoView();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragged is not null)
        {
            e.Pointer.Capture(null);
        }
    }

    // However the drag ends: the button is let go, or something else takes the pointer.
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_dragged is var (row, from))
        {
            _dragged = null;
            Cursor = null;
            _page?.Drop(row, from);
        }
    }
}
