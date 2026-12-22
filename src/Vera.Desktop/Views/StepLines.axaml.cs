using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Vera.Desktop.Views;

public partial class StepLines : UserControl
{
    public static readonly StyledProperty<bool> IsAloneProperty = AvaloniaProperty.Register<StepLines, bool>(nameof(IsAlone));

    public StepLines() => InitializeComponent();

    /// <summary>The only step that shows, not one in a list: always open, whatever the tester did to it in the list, with nothing to click.</summary>
    public bool IsAlone
    {
        get => GetValue(IsAloneProperty);
        set => SetValue(IsAloneProperty, value);
    }

    /// <summary>Whether the parts show, from <see cref="IsAlone"/>, and the step's HasParts and IsOpen.</summary>
    public static FuncMultiValueConverter<bool, bool> ShowsParts { get; } = new(values => values.ToList() is [var alone, var has, var open] && has && (alone || open));
}
