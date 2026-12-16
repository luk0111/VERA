using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Microsoft.Extensions.Time.Testing;

using SkiaSharp;

using Vera.Core;
using Vera.Vision.Frames;
using Vera.Vision.Viewer.Theming;
using Vera.Vision.Viewer.ViewModels;
using Vera.Vision.Viewer.Views;

namespace Vera.Vision.Viewer.Tests.Ui;

[Collection(Ui.Collection)]
public sealed class LabShellViewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vera-shell-" + Guid.NewGuid().ToString("N"));

    private string Frames => Path.Combine(_root, "frames");

    private ThemeSettings Settings => new(Path.Combine(_root, "vision-lab.json"));

    public void Dispose()
    {
        Ui.Run(() => Application.Current!.RequestedThemeVariant = ThemeVariant.Default);
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(ThemePreference.Light)]
    [InlineData(ThemePreference.Dark)]
    public void Shell_loads_with_frames_in_both_themes(ThemePreference theme)
    {
        WriteFrames(2);
        Settings.Save(theme);

        Ui.Run(() =>
        {
            var (window, shell) = Show();

            Application.Current!.ActualThemeVariant.ShouldBe(ThemeVariants.From(theme));
            shell.GetLogicalDescendants().OfType<FrameBrowserView>().ShouldHaveSingleItem();
            window.CaptureRenderedFrame().ShouldNotBeNull();
            window.Close();
        });
    }

    [Fact]
    public void Shell_loads_with_an_empty_folder() => Ui.Run(() =>
    {
        var (window, shell) = Show();

        shell.Browser().IsEmpty.ShouldBeTrue();
        window.CaptureRenderedFrame().ShouldNotBeNull();
        window.Close();
    });

    [Fact]
    public void Theme_radio_switches_the_app_variant() => Ui.Run(() =>
    {
        var (window, shell) = Show();

        Radio(shell, "DarkTheme").IsChecked = true;
        Application.Current!.ActualThemeVariant.ShouldBe(ThemeVariant.Dark);
        Settings.Load().ShouldBe(ThemePreference.Dark);

        Radio(shell, "LightTheme").IsChecked = true;
        Application.Current.ActualThemeVariant.ShouldBe(ThemeVariant.Light);
        ((LabShellViewModel)shell.DataContext!).Theme.Preference.ShouldBe(ThemePreference.Light);
        window.Close();
    });

    [Fact]
    public void Ctrl_2_shows_compare_and_ctrl_1_stages() => Ui.Run(() =>
    {
        var (window, shell) = Show();

        window.KeyPress(Key.D2, RawInputModifiers.Control, PhysicalKey.Digit2, "2");
        shell.Browser().Mode.ShouldBe(ViewMode.Compare);
        Radio(shell, "CompareMode").IsChecked.ShouldBe(true);

        window.KeyPress(Key.D1, RawInputModifiers.Control, PhysicalKey.Digit1, "1");
        shell.Browser().Mode.ShouldBe(ViewMode.Stages);
        window.Close();
    });

    [Fact]
    public void Ctrl_O_asks_for_a_folder() => Ui.Run(() =>
    {
        var (window, shell) = Show();
        var asked = 0;
        shell.OpenFolderRequested += (_, _) => asked++;

        window.KeyPress(Key.O, RawInputModifiers.Control, PhysicalKey.O, "o");

        asked.ShouldBe(1);
        window.Close();
    });

    /// <summary>Writes the screenshots Luca looks at, when VERA_LAB_SCREENSHOTS names a folder. Otherwise does nothing.</summary>
    [Fact]
    public void Screenshots()
    {
        var output = Environment.GetEnvironmentVariable("VERA_LAB_SCREENSHOTS");
        if (string.IsNullOrEmpty(output))
        {
            return;
        }

        Directory.CreateDirectory(output);
        WriteFrames(4);
        Ui.Run(() =>
        {
            foreach (var theme in new[] { ThemePreference.Dark, ThemePreference.Light })
            {
                Settings.Save(theme);
                var (window, shell) = Show(1400, 860);
                Save(window, Path.Combine(output, $"{theme}-stages.png".ToLowerInvariant()));
                shell.Browser().IsCompare = true;
                Save(window, Path.Combine(output, $"{theme}-compare.png".ToLowerInvariant()));
                window.Close();

                var (empty, _) = Show(1400, 860, Path.Combine(_root, "none"));
                Save(empty, Path.Combine(output, $"{theme}-empty.png".ToLowerInvariant()));
                empty.Close();
            }
        });
    }

    private (Window Window, LabShellView Shell) Show(double width = 1280, double height = 800, string? folder = null)
    {
        var shell = new LabShellView { DataContext = new LabShellViewModel(new FrameBrowserViewModel(folder ?? Frames), new ThemeViewModel(Settings)) };
        var window = new Window { Width = width, Height = height, Content = shell };
        window[!TemplatedControl.BackgroundProperty] = new DynamicResourceExtension("CanvasBrush");
        window.Show();
        Settle();
        return (window, shell);
    }

    private static void Settle()
    {
        for (var i = 0; i < 20; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Save(Window window, string path)
    {
        Settle();
        Thread.Sleep(300); // Let the cross-fade finish.
        Settle();
        window.CaptureRenderedFrame().ShouldNotBeNull().Save(path, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }

    private static RadioButton Radio(Control root, string name) =>
        root.GetVisualDescendants().OfType<RadioButton>().Single(r => r.Name == name);

    private void WriteFrames(int count)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 14, 0, 0, TimeSpan.Zero));
        var sink = new FolderFrameSink(Frames, 100, time);
        string[] windows = ["Invoice - Contoso ERP", "Settings", "Customer details - Contoso ERP", "Save as"];
        for (var i = 0; i < count; i++)
        {
            time.Advance(TimeSpan.FromSeconds(7));
            var frame = sink.Write(new FrameDraft(
                i % 3 == 1 ? FrameSources.Preview : FrameSources.Model,
                windows[i % windows.Length],
                [
                    new StageImage("original", new Dictionary<string, string>(), Screen(color: true), 640, 400),
                    new StageImage("Grayscale", new Dictionary<string, string> { ["Amount"] = "1" }, Screen(color: false), 640, 400),
                    new StageImage("Resize", new Dictionary<string, string> { ["MaxWidth"] = "1280" }, Screen(color: false), 640, 400),
                ],
                Screen(color: false),
                PixelTransform.Identity,
                BoundaryOrigins.Model,
                [
                    new FrameBoundary(1, "Button", "Save", new ScreenRect(440, 340, 80, 28)),
                    new FrameBoundary(2, "Button", "Cancel", new ScreenRect(530, 340, 80, 28)),
                    new FrameBoundary(3, "Edit", "Customer", new ScreenRect(40, 80, 300, 26)),
                    new FrameBoundary(4, "Edit", "Amount", new ScreenRect(40, 130, 300, 26)),
                ]))!;
            if (i % 2 == 0)
            {
                sink.SetAnswer(frame, new FrameAnswer("Click", 1, "It is the Save button"));
            }
        }
    }

    // A small fake app window: title bar, two fields and two buttons.
    private static byte[] Screen(bool color)
    {
        using var bitmap = new SKBitmap(640, 400);
        using var canvas = new SKCanvas(bitmap);
        SKColor Pick(SKColor c)
        {
            if (color)
            {
                return c;
            }

            var y = (byte)((0.299 * c.Red) + (0.587 * c.Green) + (0.114 * c.Blue));
            return new SKColor(y, y, y);
        }

        canvas.Clear(Pick(new SKColor(0xF3, 0xF3, 0xF3)));
        using var paint = new SKPaint();
        paint.Color = Pick(new SKColor(0x2B, 0x57, 0x9A));
        canvas.DrawRect(0, 0, 640, 40, paint);
        paint.Color = Pick(SKColors.White);
        canvas.DrawRect(40, 80, 300, 26, paint);
        canvas.DrawRect(40, 130, 300, 26, paint);
        paint.Color = Pick(new SKColor(0x00, 0x78, 0xD4));
        canvas.DrawRect(440, 340, 80, 28, paint);
        paint.Color = Pick(new SKColor(0xCC, 0xCC, 0xCC));
        canvas.DrawRect(530, 340, 80, 28, paint);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}

internal static class ShellExtensions
{
    public static FrameBrowserViewModel Browser(this LabShellView shell) => ((LabShellViewModel)shell.DataContext!).Browser;
}
