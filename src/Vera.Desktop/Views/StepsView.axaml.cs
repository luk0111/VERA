using System.Collections.Specialized;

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
    // How far a press has to move before the page may scroll: a click near an edge is no drag.
    private const double DragStart = 4;

    // How near the top or bottom the pointer makes the page scroll, and the most it scrolls at once.
    private const double Edge = 48;
    private const double Fastest = 32;

    // How far into a tall row passes it: its middle may be further than the window is high.
    private const double Reach = 32;

    // A hand that goes back less than this hasn't turned around.
    private const double Shake = 8;

    private readonly DispatcherTimer _scrolling = new() { Interval = TimeSpan.FromMilliseconds(30) };

    private StepsViewModel? _page;

    // The row being dragged by its number, where it started, and the pointer that holds it.
    private (StepRow Row, int From, IPointer Pointer, Point Pressed)? _dragged;

    // Where the pointer is in the window, and the furthest it got in the list the way it is going.
    private Point _at;
    private double _furthest;
    private bool _down;

    // The way the hand is going on the screen, 0 until it leaves the press, and how far it got: only that edge scrolls.
    private int _heading;
    private double _turn;

    // Where the cursor was in the text of a step moved with the keys.
    private int? _caret;

    /// <summary>A step is being dragged, and the page scrolls when the pointer is at an edge.</summary>
    internal bool IsScrolling => _scrolling.IsEnabled;

    public StepsView()
    {
        InitializeComponent();
        // Before the text box, which would take the arrows for itself.
        AddHandler(KeyDownEvent, MoveWithKeys, RoutingStrategies.Tunnel);
        _scrolling.Tick += (_, _) => ScrollAtEdge();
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

    // A question over the window: nothing under it may go on moving.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsEffectivelyEnabledProperty && !IsEffectivelyEnabled)
        {
            EndDrag();
        }
    }

    private void Follow(StepsViewModel? page)
    {
        // While the page it belongs to is still known.
        if (page != _page)
        {
            EndDrag();
        }

        if (_page is not null)
        {
            _page.Focus -= PutCursorIn;
            _page.Steps.CollectionChanged -= EndDragOfGoneRow;
        }

        _page = page;
        if (_page is not null)
        {
            _page.Focus += PutCursorIn;
            _page.Steps.CollectionChanged += EndDragOfGoneRow;
        }
    }

    // Deleted with the keys while the mouse button is still held.
    private void EndDragOfGoneRow(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_dragged is var (row, _, _, _) && _page?.Steps.Contains(row) == false)
        {
            EndDrag();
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

    // Its row is gone, so the keyboard would be nowhere. A click with the mouse shows no ring, and puts it nowhere.
    private void AfterDelete(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.Classes.Contains(":focus-visible") == true)
        {
            Dispatcher.UIThread.Post(
                () =>
                {
                    UpdateLayout();
                    UndoButton.Focus(NavigationMethod.Tab);
                },
                DispatcherPriority.Background);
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
        _at = e.GetPosition(this);
        (_furthest, _down) = (_at.Y + Scroller.Offset.Y, true);
        (_turn, _heading) = (_at.Y, 0);
        _dragged = (row, _page.Steps.IndexOf(row), e.Pointer, _at);
        Cursor = new Cursor(StandardCursorType.SizeNorthSouth);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragged is not var (_, _, _, pressed))
        {
            return;
        }

        _at = e.GetPosition(this);
        if (Math.Abs(_at.Y - pressed.Y) > DragStart)
        {
            _scrolling.Start();
        }

        var moved = _at.Y - _turn;
        if (moved * _heading > 0 || Math.Abs(moved) > (_heading == 0 ? DragStart : Shake))
        {
            (_turn, _heading) = (_at.Y, Math.Sign(moved));
        }

        Place();
    }

    // The page holds the pointer, so the wheel doesn't reach the list by itself.
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_dragged is null)
        {
            return;
        }

        e.Handled = true;
        _at = e.GetPosition(this);
        ScrollBy(-e.Delta.Y * 50);
    }

    // On a timer, so that holding still is enough: faster the further into the edge, or past it.
    private void ScrollAtEdge()
    {
        var (above, below) = (Edge - _at.Y, _at.Y - (Bounds.Height - Edge));
        var past = below > 0 ? below : above > 0 ? -above : 0;
        // In the zone only for a hand on its way there; past the edge it can mean nothing else.
        if (past != 0 && (Math.Sign(past) == _heading || _at.Y < 0 || _at.Y > Bounds.Height))
        {
            ScrollBy(Math.Clamp(past / 4, -Fastest, Fastest));
        }
    }

    private void ScrollBy(double by)
    {
        var end = Math.Max(0, Scroller.Extent.Height - Scroller.Viewport.Height);
        Scroller.Offset = Scroller.Offset.WithY(Math.Clamp(Scroller.Offset.Y + by, 0, end));
        UpdateLayout();
        Place();
    }

    // The dragged row goes past every row the pointer has passed, the way it is going.
    private void Place()
    {
        if (_page is null || _dragged is not var (row, _, _, _))
        {
            return;
        }

        var y = _at.Y + Scroller.Offset.Y;
        if (_down ? y > _furthest : y < _furthest)
        {
            _furthest = y;
        }
        else if (Math.Abs(y - _furthest) > Shake)
        {
            (_furthest, _down) = (y, !_down);
        }

        var from = _page.Steps.IndexOf(row);
        var next = _down ? 1 : -1;
        var to = from;
        while (from >= 0 && to + next >= 0 && to + next < _page.Steps.Count && Passed(_page.Steps[to + next]))
        {
            to += next;
        }

        if (to != from)
        {
            _page.Drag(row, to);
            UpdateLayout();
        }
    }

    // Past its middle, or far enough into a tall one.
    private bool Passed(StepRow other)
    {
        if (List.ContainerFromItem(other) is not { } line)
        {
            return false;
        }

        var top = line.TranslatePoint(default, this)!.Value.Y;
        var reach = Math.Min(line.Bounds.Height / 2, Reach);
        return _down ? _at.Y > top + reach : _at.Y <= top + line.Bounds.Height - reach;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        EndDrag();
    }

    // Something else takes the pointer.
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndDrag();
    }

    // However the drag ends.
    private void EndDrag()
    {
        if (_dragged is not var (row, from, pointer, _))
        {
            return;
        }

        _dragged = null;
        _scrolling.Stop();
        Cursor = null;
        if (pointer.Captured == this)
        {
            pointer.Capture(null);
        }

        _page?.Drop(row, from);
    }
}
