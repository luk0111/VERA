using Avalonia.Controls;

namespace Vera.Desktop.Views;

/// <summary>Under a list of tests: what was deleted, and Undo.</summary>
public partial class DeletedBar : UserControl
{
    public DeletedBar() => InitializeComponent();

    public Button Undo => UndoButton;
}
