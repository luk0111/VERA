using Avalonia.Styling;

namespace Vera.Vision.Viewer.Theming;

public static class ThemeVariants
{
    /// <summary>System follows the OS (<see cref="ThemeVariant.Default"/>).</summary>
    public static ThemeVariant From(ThemePreference preference) => preference switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
