using Vera.Vision.Viewer.Theming;

namespace Vera.Vision.Viewer.ViewModels;

/// <summary>The System / Light / Dark switch. Saves each change; the app listens to <see cref="PreferenceChanged"/> and repaints.</summary>
public sealed class ThemeViewModel : ObservableObject
{
    private readonly ThemeSettings _settings;
    private ThemePreference _preference;

    public ThemeViewModel(ThemeSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _preference = settings.Load();
    }

    public event EventHandler? PreferenceChanged;

    public ThemePreference Preference
    {
        get => _preference;
        set
        {
            if (!Set(ref _preference, value))
            {
                return;
            }

            _settings.Save(value);
            Raise(nameof(IsSystem));
            Raise(nameof(IsLight));
            Raise(nameof(IsDark));
            PreferenceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // One per radio button. Unchecking one picks nothing: the newly checked one does.
    public bool IsSystem
    {
        get => Preference == ThemePreference.System;
        set => Pick(value, ThemePreference.System);
    }

    public bool IsLight
    {
        get => Preference == ThemePreference.Light;
        set => Pick(value, ThemePreference.Light);
    }

    public bool IsDark
    {
        get => Preference == ThemePreference.Dark;
        set => Pick(value, ThemePreference.Dark);
    }

    private void Pick(bool isChecked, ThemePreference preference)
    {
        if (isChecked)
        {
            Preference = preference;
        }
    }
}
