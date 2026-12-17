using Avalonia.Controls;

namespace Vera.Desktop.Views;

/// <summary>Shown instead of VERA when its settings can't be read.</summary>
public partial class ProblemWindow : Window
{
    public ProblemWindow()
        : this("")
    {
    }

    public ProblemWindow(string problem)
    {
        InitializeComponent();
        Problem.Text = problem;
    }
}
