using System.Diagnostics;

using Vera.Core;

namespace Vera.Adapters.Mac.Tests;

/// <summary>Runs against a real keychain made for the test, never the tester's own.</summary>
public sealed class MacKeychainSecretStoreTests : IDisposable
{
    private readonly string _keychain = Path.Combine(Path.GetTempPath(), $"vera test {Guid.NewGuid():N}.keychain-db");
    private readonly string _name = "test-" + Guid.NewGuid().ToString("N");
    private readonly MacKeychainSecretStore _store;

    public MacKeychainSecretStoreTests()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a Mac has a Keychain.");
        Security("create-keychain", "-p", "test", _keychain);
        _store = new MacKeychainSecretStore(_keychain);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Variable => EnvironmentSecretStore.VariableName(_name);

    public void Dispose()
    {
        if (File.Exists(_keychain))
        {
            Security("delete-keychain", _keychain);
        }

        Environment.SetEnvironmentVariable(Variable, null);
    }

    [Theory]
    [InlineData("AIza-made_up-key")]
    [InlineData("with \"quotes\", spaces, \\ and 'more' $HOME")]
    [InlineData("parolă cu ș și 🙂")]
    [InlineData("two\nlines")]
    public async Task A_saved_value_comes_back_as_it_was(string value)
    {
        await _store.SetAsync(_name, value, Ct);

        (await _store.GetAsync(_name, Ct)).ShouldBe(value);
    }

    [Fact]
    public async Task Saving_again_replaces_the_value()
    {
        await _store.SetAsync(_name, "old", Ct);
        await _store.SetAsync(_name, "new", Ct);

        (await _store.GetAsync(_name, Ct)).ShouldBe("new");
    }

    [Fact]
    public async Task Nothing_saved_is_null_and_removing_it_does_nothing()
    {
        (await _store.GetAsync(_name, Ct)).ShouldBeNull();

        await _store.DeleteAsync(_name, Ct);
    }

    [Fact]
    public async Task A_removed_value_is_gone()
    {
        await _store.SetAsync(_name, "value", Ct);
        await _store.DeleteAsync(_name, Ct);

        (await _store.GetAsync(_name, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task A_key_set_in_the_terminal_still_works()
    {
        Environment.SetEnvironmentVariable(Variable, "from-terminal");

        (await _store.GetAsync(_name, Ct)).ShouldBe("from-terminal");
    }

    // Otherwise a new key pasted in VERA would do nothing while an old one is set in the terminal.
    [Fact]
    public async Task A_saved_value_wins_over_the_terminals()
    {
        Environment.SetEnvironmentVariable(Variable, "from-terminal");
        await _store.SetAsync(_name, "saved", Ct);

        (await _store.GetAsync(_name, Ct)).ShouldBe("saved");
    }

    [Fact]
    public async Task The_list_has_the_names_only()
    {
        await _store.SetAsync(_name, "the-value", Ct);

        var names = await _store.ListAsync(Ct);

        names.ShouldContain(_name);
        names.ShouldNotContain(n => n.Contains("the-value", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("a\" -w x")]
    [InlineData("a\nb")]
    [InlineData("-a")]
    public async Task A_name_can_never_become_a_command(string name) =>
        await Should.ThrowAsync<ArgumentException>(() => _store.SetAsync(name, "value", Ct));

    // The tool cuts longer lines without saying so.
    [Fact]
    public async Task A_value_that_is_too_long_is_refused_without_showing_it()
    {
        var error = await Should.ThrowAsync<ArgumentException>(() => _store.SetAsync(_name, new string('x', 5000), Ct));

        error.Message.ShouldNotContain("xxx");
    }

    [Fact]
    public async Task A_keychain_that_cant_be_used_says_so_without_the_value()
    {
        var store = new MacKeychainSecretStore(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.keychain-db"));

        var error = await Should.ThrowAsync<InvalidOperationException>(() => store.SetAsync(_name, "the-value", Ct));

        error.Message.ShouldContain("Keychain");
        error.Message.ShouldNotContain("the-value");
    }

    private static void Security(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("/usr/bin/security", arguments))!;
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
    }
}
