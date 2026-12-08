namespace Vera.Core;

/// <summary>A point in a screenshot's pixels, in the same space as <see cref="UiElement.Bounds"/>.</summary>
public sealed record ScreenPoint(int X, int Y);

/// <summary>
/// What an action aims at: a numbered element of the latest <see cref="ScreenState"/>, or a point on its screenshot.
/// An element can come from the operating system's list or be a box found in the picture (<see cref="ElementSource"/>):
/// both are numbered the same way. A point is for what nothing was found for.
/// </summary>
public abstract record ActionTarget
{
    private protected ActionTarget()
    {
    }

    /// <param name="id">The element's number; 0 is the window itself.</param>
    public static ElementTarget Element(int id) =>
        id >= 0 ? new ElementTarget(id) : throw new ArgumentOutOfRangeException(nameof(id), id, "An element number is 0 or more.");

    public static PointTarget At(ScreenPoint point) => new(point ?? throw new ArgumentNullException(nameof(point)));
}

/// <summary>A numbered element of the latest reading.</summary>
public sealed record ElementTarget(int Id) : ActionTarget;

/// <summary>A point on the latest reading's screenshot.</summary>
public sealed record PointTarget(ScreenPoint Point) : ActionTarget;

/// <summary>How to click.</summary>
public enum ClickKind
{
    Left,
    Right,

    /// <summary>Two left clicks. Not <c>Double</c>: the name of a type isn't allowed as a value here.</summary>
    DoubleClick,
}
