using Vera.Desktop.ViewModels;

namespace Vera.Desktop.Tests;

public sealed class CommandTests
{
    [Fact]
    public async Task A_slow_command_pressed_twice_runs_once_and_is_off_meanwhile()
    {
        var runs = 0;
        var work = new TaskCompletionSource();
        var command = new Command(() =>
        {
            runs++;
            return work.Task;
        });
        var told = Told(command);

        var first = command.RunAsync();
        command.CanExecute().ShouldBeFalse();
        await command.RunAsync();
        runs.ShouldBe(1);

        work.SetResult();
        await first;
        told.ShouldBe([false, true]);
        await command.RunAsync();
        runs.ShouldBe(2);
    }

    [Fact]
    public async Task A_command_that_is_done_at_once_never_says_it_is_off()
    {
        var runs = 0;
        var command = new Command(() => { runs++; });
        var told = Told(command);

        await command.RunAsync();
        await command.RunAsync();

        runs.ShouldBe(2);
        told.ShouldNotContain(false);
    }

    // What a button on this command is told each time: on or off.
    private static List<bool> Told(Command command)
    {
        List<bool> told = [];
        command.CanExecuteChanged += (_, _) => told.Add(command.CanExecute());
        return told;
    }
}
