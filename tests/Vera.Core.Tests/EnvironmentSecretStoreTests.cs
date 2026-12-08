namespace Vera.Core.Tests;

public sealed class EnvironmentSecretStoreTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("gemini", "VERA_GEMINI_API_KEY")]
    [InlineData("open-ai", "VERA_OPEN_AI_API_KEY")]
    public void The_variable_name_comes_from_the_secret_name(string name, string variable)
    {
        EnvironmentSecretStore.VariableName(name).ShouldBe(variable);
    }

    [Fact]
    public async Task Get_reads_the_variable()
    {
        var name = "test-" + Guid.NewGuid().ToString("N");
        var variable = EnvironmentSecretStore.VariableName(name);
        Environment.SetEnvironmentVariable(variable, "value-1");
        try
        {
            (await new EnvironmentSecretStore().GetAsync(name, Ct)).ShouldBe("value-1");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public async Task Get_returns_null_when_the_variable_is_not_set()
    {
        (await new EnvironmentSecretStore().GetAsync("test-" + Guid.NewGuid().ToString("N"), Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task Set_is_not_supported_and_names_the_variable()
    {
        var error = await Should.ThrowAsync<NotSupportedException>(
            () => new EnvironmentSecretStore().SetAsync("gemini", "secret-value", Ct));

        error.Message.ShouldContain("VERA_GEMINI_API_KEY");
        error.Message.ShouldNotContain("secret-value");
    }

    [Fact]
    public async Task List_gives_the_names_of_the_secrets_that_are_set()
    {
        var name = "list-test-" + Guid.NewGuid().ToString("N")[..8];
        var variable = EnvironmentSecretStore.VariableName(name);
        Environment.SetEnvironmentVariable(variable, "made-up-value");
        try
        {
            (await new EnvironmentSecretStore().ListAsync(Ct)).ShouldContain(name.Replace('-', '_'));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Fact]
    public async Task Delete_is_not_supported_and_names_the_variable()
    {
        var error = await Should.ThrowAsync<NotSupportedException>(() => new EnvironmentSecretStore().DeleteAsync("gemini", Ct));

        error.Message.ShouldContain("VERA_GEMINI_API_KEY");
    }

    [Fact]
    public async Task The_same_store_holds_model_keys_until_test_secrets_move()
    {
        var name = "key-test-" + Guid.NewGuid().ToString("N")[..8];
        var variable = EnvironmentSecretStore.VariableName(name);
        Environment.SetEnvironmentVariable(variable, "made-up-key");
        try
        {
            var keys = new EnvironmentSecretStore().ShouldBeAssignableTo<IApiKeyStore>();

            (await keys!.GetAsync(name, Ct)).ShouldBe("made-up-key");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }
}
