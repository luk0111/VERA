using System.Diagnostics;

namespace Vera.Adapters.Desktop.Tests;

public sealed class ForegroundSwitchTests
{
    private const nint Window = 42;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_app_already_in_front_is_left_alone()
    {
        var api = new FakeForegroundApi(worksAfter: 0);

        (await Switch(api).BringToFrontAsync(Window, Ct)).ShouldBeFalse();

        api.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_plain_request_that_works_is_enough()
    {
        var api = new FakeForegroundApi(worksAfter: 1);

        (await Switch(api).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["request"]);
    }

    [Fact]
    public async Task A_refused_request_is_tried_again_after_an_empty_input()
    {
        var api = new FakeForegroundApi(worksAfter: 3);

        (await Switch(api).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["request", "input", "request"]);
    }

    [Fact]
    public async Task The_last_try_shares_the_input_of_the_window_in_front()
    {
        var api = new FakeForegroundApi(worksAfter: 4);

        (await Switch(api).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["request", "input", "request", "attached"]);
    }

    [Fact]
    public async Task A_window_that_never_comes_to_the_front_is_an_error()
    {
        var api = new FakeForegroundApi(worksAfter: int.MaxValue);

        var error = await Should.ThrowAsync<InvalidOperationException>(() => Switch(api).BringToFrontAsync(Window, Ct));

        error.Message.ShouldBe(ForegroundSwitch.Refused);
        api.Calls.ShouldBe(["request", "input", "request", "attached"]);
    }

    [Fact]
    public async Task A_window_that_comes_to_the_front_late_is_waited_for()
    {
        var api = new FakeForegroundApi(worksAfter: 1, checksUntilInFront: 3);

        (await new ForegroundSwitch(api, TimeSpan.FromSeconds(5)).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["request"]);
    }

    [Fact]
    public async Task A_minimized_window_is_restored_first()
    {
        var api = new FakeForegroundApi(worksAfter: 1) { Minimized = true };

        (await Switch(api).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["restore"]);
        api.Minimized.ShouldBeFalse();
    }

    [Fact]
    public async Task A_restored_window_that_is_still_behind_is_brought_up()
    {
        var api = new FakeForegroundApi(worksAfter: 2) { Minimized = true };

        (await Switch(api).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["restore", "request"]);
    }

    [Fact]
    public async Task A_window_that_stays_minimized_is_an_error()
    {
        var api = new FakeForegroundApi(worksAfter: 0) { Minimized = true, Restores = false };

        var error = await Should.ThrowAsync<InvalidOperationException>(() => Switch(api).BringToFrontAsync(Window, Ct));

        error.Message.ShouldBe(ForegroundSwitch.NotRestored);
        api.Calls.ShouldBe(["restore"]);
    }

    [Fact]
    public async Task A_window_that_restores_slowly_is_waited_for_longer_than_a_try()
    {
        var api = new FakeForegroundApi(worksAfter: 1) { Minimized = true, ChecksUntilRestored = 3 };

        (await new ForegroundSwitch(api, TimeSpan.Zero, TimeSpan.FromSeconds(5)).BringToFrontAsync(Window, Ct)).ShouldBeTrue();

        api.Calls.ShouldBe(["restore"]);
    }

    [Fact]
    public async Task A_restored_window_is_given_time_to_finish_its_animation()
    {
        var api = new FakeForegroundApi(worksAfter: 1) { Minimized = true };
        var clock = Stopwatch.StartNew();

        await new ForegroundSwitch(api, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.FromMilliseconds(300)).BringToFrontAsync(Window, Ct);

        clock.Elapsed.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(300));
    }

    private static ForegroundSwitch Switch(FakeForegroundApi api) => new(api, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);

    /// <summary>The app is in front once <paramref name="worksAfter"/> calls were made, and then only from the <paramref name="checksUntilInFront"/>-th check on.</summary>
    private sealed class FakeForegroundApi(int worksAfter, int checksUntilInFront = 1) : IForegroundApi
    {
        private int _checks;

        public List<string> Calls { get; } = [];

        public bool Minimized { get; set; }

        /// <summary>Whether <see cref="Restore"/> takes the window out of the taskbar.</summary>
        public bool Restores { get; init; } = true;

        /// <summary>Like the real call, <see cref="Restore"/> doesn't wait: the window is restored from this check after it on.</summary>
        public int ChecksUntilRestored { get; init; } = 1;

        private bool _restoreAsked;

        private int _restoreChecks;

        public bool IsInFront(nint window) => Calls.Count >= worksAfter && ++_checks >= checksUntilInFront;

        public void Request(nint window) => Calls.Add("request");

        public void SendEmptyInput() => Calls.Add("input");

        public void RequestAttached(nint window) => Calls.Add("attached");

        public bool IsMinimized(nint window)
        {
            if (_restoreAsked && Restores && ++_restoreChecks >= ChecksUntilRestored)
            {
                Minimized = false;
            }

            return Minimized;
        }

        public void Restore(nint window)
        {
            Calls.Add("restore");
            _restoreAsked = true;
        }
    }
}
