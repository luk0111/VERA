using System.Windows.Input;

using Vera.Desktop.Services;

namespace Vera.Desktop.ViewModels;

/// <summary>What a button does. A press while it is still working is ignored.</summary>
public sealed class Command : ICommand
{
    private readonly Func<Task> _run;
    private readonly Func<bool>? _can;
    private bool _running;

    public Command(Func<Task> run, Func<bool>? can = null) => (_run, _can) = (run, can);

    public Command(Action run, Func<bool>? can = null)
        : this(
            () =>
            {
                run();
                return Task.CompletedTask;
            },
            can)
    {
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter = null) => !_running && (_can?.Invoke() ?? true);

    public void Execute(object? parameter = null) => Unwatched.Start(RunAsync());

    /// <summary>Like a press, for who needs to know when it is done.</summary>
    public async Task RunAsync()
    {
        if (!CanExecute())
        {
            return;
        }

        _running = true;
        try
        {
            var work = _run();
            if (!work.IsCompleted)
            {
                // Only for work that takes a while: a button that is off, even for a moment, loses the keyboard.
                Refresh();
            }

            await work;
        }
        finally
        {
            _running = false;
            Refresh();
        }
    }

    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
