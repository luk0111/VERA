using Microsoft.Extensions.DependencyInjection;

using SkiaSharp;

using Vera.Core;
using Vera.Input;

namespace Vera.Desktop.Services;

/// <summary>VERA's window while it floats over the app being tested. Can be called from any thread.</summary>
public interface IFloatingWindow
{
    /// <summary>Where it is, in the units pictures are asked in.</summary>
    ScreenRect Place { get; }

    /// <summary>A part of it in one strong color, to find it in a picture.</summary>
    ScreenRect Mark { get; }

    /// <summary>Asks the computer to keep it out of pictures. Whether that worked has to be checked.</summary>
    Task LeaveOutAsync(bool yes);

    Task ShowAsync(bool yes);

    Task LetClicksThroughAsync(bool yes);
}

/// <summary>
/// The screen, mouse and keyboard of a test, with VERA's window over the app: its pictures never show that window, and its clicks go through it.
/// </summary>
public sealed class FloatingScreen(IScreen screen) : IScreen
{
    // A color may come out a little different, e.g. when a picture was taken another way.
    private const int SameColor = 40;
    private const double SameMark = 0.1;

    // The app may move a little between the two pictures, e.g. a video.
    private const double SameWhole = 0.25;

    // Clicks reach the app a moment after they are sent.
    private static readonly TimeSpan AfterInput = TimeSpan.FromMilliseconds(60);

    // The window is set on its own thread while the test takes pictures on another: both parts change together, or not at all.
    private Floating? _floating;

    /// <summary>The window that floats now; null when there is none.</summary>
    public IFloatingWindow? Window
    {
        get => Volatile.Read(ref _floating)?.Window;
        set => Volatile.Write(ref _floating, value is null ? null : new Floating(value, IsLeftOut: null));
    }

    /// <summary>Puts this in place of the screen VERA's adapters use.</summary>
    public static void AddTo(IServiceCollection services)
    {
        var screen = Take<IScreen>(services);
        services.AddSingleton(sp => new FloatingScreen(screen(sp)));
        services.AddSingleton<IScreen>(sp => sp.GetRequiredService<FloatingScreen>());

        var front = Take<IFrontWindow>(services);
        services.AddSingleton<IFrontWindow>(sp => new FloatingFront(front(sp), sp.GetRequiredService<FloatingScreen>()));
    }

    // Removes the real one from the services; what it returns makes it.
    private static Func<IServiceProvider, T> Take<T>(IServiceCollection services)
    {
        var real = services.Last(s => s.ServiceType == typeof(T));
        services.Remove(real);
        return sp => (T)(real.ImplementationFactory?.Invoke(sp) ?? real.ImplementationInstance ?? ActivatorUtilities.CreateInstance(sp, real.ImplementationType!));
    }

    public Task<ScreenFrame> ScreenshotAsync(double? scale = null, CancellationToken ct = default) =>
        PictureAsync(() => screen.ScreenshotAsync(scale, ct), whole: true, ct);

    public Task<ScreenFrame> ScreenshotAreaAsync(int left, int top, int width, int height, CancellationToken ct = default) =>
        PictureAsync(() => screen.ScreenshotAreaAsync(left, top, width, height, ct), whole: false, ct);

    public Task MoveAsync(int x, int y, CancellationToken ct = default) => ThroughAsync(() => screen.MoveAsync(x, y, ct));

    public Task ClickAsync(int x, int y, MouseButton button = MouseButton.Left, int clicks = 1, CancellationToken ct = default) =>
        ThroughAsync(() => screen.ClickAsync(x, y, button, clicks, ct));

    public Task ScrollAsync(int x, int y, int deltaY, int deltaX = 0, CancellationToken ct = default) =>
        ThroughAsync(() => screen.ScrollAsync(x, y, deltaY, deltaX, ct));

    public Task DragAsync(int fromX, int fromY, int toX, int toY, MouseButton button = MouseButton.Left, CancellationToken ct = default) =>
        ThroughAsync(() => screen.DragAsync(fromX, fromY, toX, toY, button, ct));

    public Task TypeTextAsync(string text, TypeTextOptions? options = null, CancellationToken ct = default) => screen.TypeTextAsync(text, options, ct);

    public Task KeyAsync(string combo, int repeat = 1, CancellationToken ct = default) => screen.KeyAsync(combo, repeat, ct);

    private async Task ThroughAsync(Func<Task> act)
    {
        if (Window is not { } window)
        {
            await act().ConfigureAwait(false);
            return;
        }

        await window.LetClicksThroughAsync(true).ConfigureAwait(false);
        try
        {
            await act().ConfigureAwait(false);
            await Task.Delay(AfterInput).ConfigureAwait(false);
        }
        finally
        {
            // So the tester can press Stop again.
            await window.LetClicksThroughAsync(false).ConfigureAwait(false);
        }
    }

    private async Task<ScreenFrame> PictureAsync(Func<Task<ScreenFrame>> take, bool whole, CancellationToken ct)
    {
        if (Volatile.Read(ref _floating) is not { } floating)
        {
            return await take().ConfigureAwait(false);
        }

        var window = floating.Window;
        if (floating.IsLeftOut is not { } leftOut)
        {
            leftOut = await IsLeftOutAsync(window, ct).ConfigureAwait(false);

            // Kept only for the window it was checked for, not for one that came meanwhile.
            Interlocked.CompareExchange(ref _floating, floating with { IsLeftOut = leftOut }, floating);
        }

        // Only pictures of an area can leave the window out on a Mac.
        if (leftOut && !whole)
        {
            return await take().ConfigureAwait(false);
        }

        await window.ShowAsync(false).ConfigureAwait(false);
        try
        {
            return await take().ConfigureAwait(false);
        }
        finally
        {
            await window.ShowAsync(true).ConfigureAwait(false);
        }
    }

    /// <param name="IsLeftOut">Whether pictures really leave the window out; null until that was checked.</param>
    private sealed record Floating(IFloatingWindow Window, bool? IsLeftOut);

    // Takes the window's place twice: as it is, and with the window really gone. Only when both are the same is the window left out of pictures.
    private async Task<bool> IsLeftOutAsync(IFloatingWindow window, CancellationToken ct)
    {
        var (place, mark) = (window.Place, window.Mark);
        try
        {
            await window.LeaveOutAsync(true).ConfigureAwait(false);
            var with = await screen.ScreenshotAreaAsync(place.X, place.Y, place.Width, place.Height, ct).ConfigureAwait(false);

            await window.LeaveOutAsync(false).ConfigureAwait(false);
            await window.ShowAsync(false).ConfigureAwait(false);
            var without = await screen.ScreenshotAreaAsync(place.X, place.Y, place.Width, place.Height, ct).ConfigureAwait(false);

            if (Same(with, without, new ScreenRect(mark.X - place.X, mark.Y - place.Y, mark.Width, mark.Height)))
            {
                await window.LeaveOutAsync(true).ConfigureAwait(false);
                return true;
            }
        }
#pragma warning disable CA1031 // Whatever went wrong, the window is then hidden for each picture. A real problem shows up when the test takes its own.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            await window.LeaveOutAsync(false).ConfigureAwait(false);
        }
        finally
        {
            await window.ShowAsync(true).ConfigureAwait(false);
        }

        return false;
    }

    internal static bool Same(ScreenFrame a, ScreenFrame b, ScreenRect mark)
    {
        using var first = SKBitmap.Decode(a.Png);
        using var second = SKBitmap.Decode(b.Png);
        if (first is null || second is null || first.Width != second.Width || first.Height != second.Height)
        {
            return false;
        }

        return Different(first, second, new SKRectI(0, 0, first.Width, first.Height)) <= SameWhole
            && Different(first, second, new SKRectI(
                (int)(mark.X * a.Scale), (int)(mark.Y * a.Scale), (int)((mark.X + mark.Width) * a.Scale), (int)((mark.Y + mark.Height) * a.Scale))) <= SameMark;
    }

    // The share of the area's pixels that changed.
    private static double Different(SKBitmap a, SKBitmap b, SKRectI area)
    {
        area.Intersect(new SKRectI(0, 0, a.Width, a.Height));
        var (all, different) = (0, 0);
        for (var y = area.Top; y < area.Bottom; y += 2)
        {
            for (var x = area.Left; x < area.Right; x += 2)
            {
                var (p, q) = (a.GetPixel(x, y), b.GetPixel(x, y));
                all++;
                if (Math.Abs(p.Red - q.Red) > SameColor || Math.Abs(p.Green - q.Green) > SameColor || Math.Abs(p.Blue - q.Blue) > SameColor)
                {
                    different++;
                }
            }
        }

        // Nothing to compare says nothing.
        return all == 0 ? 1 : (double)different / all;
    }
}

/// <summary>
/// While VERA's window floats, the app stays in front: the window is above it anyway, and its normal window is hidden,
/// so what would get the front back could be any other app, over the one being tested.
/// </summary>
public sealed class FloatingFront(IFrontWindow front, FloatingScreen screen) : IFrontWindow
{
    public FrontWindow? Current() => screen.Window is null ? front.Current() : null;

    public Task<bool> BringBackAsync(FrontWindow window, CancellationToken ct) => front.BringBackAsync(window, ct);
}
