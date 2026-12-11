namespace Vera.Application.Tests;

public sealed class VisionLabLauncherTests
{
    private const string Lab = @"C:\vera\lab\Vera.Vision.Lab.exe";

    [Fact]
    public void The_lab_starts_with_the_full_frames_folder()
    {
        string? exe = null, argument = null;
        var launcher = new VisionLabLauncher(_ => true, _ => false, (e, a) => (exe, argument) = (e, a));

        launcher.TryStart(Lab, "runs/vision").ShouldBeNull();

        exe.ShouldBe(Lab);
        argument.ShouldBe($"\"{Path.GetFullPath("runs/vision")}\"");
    }

    [Fact]
    public void A_running_lab_is_not_started_again()
    {
        var started = false;
        var launcher = new VisionLabLauncher(_ => true, name => name == "Vera.Vision.Lab", (_, _) => started = true);

        launcher.TryStart(Lab, "runs/vision").ShouldBeNull();

        started.ShouldBeFalse();
    }

    [Fact]
    public void A_missing_lab_is_reported_not_thrown()
    {
        var launcher = new VisionLabLauncher(_ => false, _ => false, (_, _) => throw new InvalidOperationException("must not start"));

        launcher.TryStart(Lab, "runs/vision").ShouldBe("Vision Lab wasn't found next to VERA.");
    }

    [Fact]
    public void A_lab_that_fails_to_start_is_reported()
    {
        var launcher = new VisionLabLauncher(_ => true, _ => false, (_, _) => throw new InvalidOperationException("access denied"));

        launcher.TryStart(Lab, "runs/vision").ShouldBe("access denied");
    }
}
