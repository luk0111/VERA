using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Vera.Vision.Viewer.Themes;

/// <summary>
/// The Lab's look in one place: Fluent with VERA's palette, a Dark and a Light set of brushes, and the shared styles.
/// Add it to an app's styles; switch with <c>Application.RequestedThemeVariant</c> (see <see cref="Theming.ThemeVariants"/>).
/// </summary>
public sealed class VisionTheme : Styles
{
    public VisionTheme() => AvaloniaXamlLoader.Load(this);
}
