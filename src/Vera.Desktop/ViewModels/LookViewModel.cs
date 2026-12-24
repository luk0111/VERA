using Vera.Desktop.Services;
using Vera.Vision.Viewer.ViewModels;

namespace Vera.Desktop.ViewModels;

/// <summary>Classic or computer vision: one saved choice, shown where the app is picked and in Settings.</summary>
public sealed class LookViewModel(IVera vera) : ObservableObject
{
    public bool Classic
    {
        get => !ComputerVision;
        set => ComputerVision = !value;
    }

    public bool ComputerVision
    {
        get => vera.Settings.PictureOnly;
        set
        {
            if (value != ComputerVision)
            {
                Unwatched.Start(vera.ChangeAsync(s => s with { PictureOnly = value }));
                Raise();
                Raise(nameof(Classic));
            }
        }
    }
}
