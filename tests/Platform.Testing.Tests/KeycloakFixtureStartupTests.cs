namespace Platform.Testing.Tests;

public sealed class KeycloakFixtureStartupTests
{
    [Fact]
    public async Task Should_FailSayingDockerIsRequired_When_DockerIsUnreachable()
    {
        // Nothing listens on port 1, which is what a stopped Docker daemon looks like.
        await using var unreachable = new KeycloakFixture("tcp://127.0.0.1:1");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await unreachable.InitializeAsync());

        Assert.Contains("Docker is required", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BaseAddress_Throws_When_NotStarted()
    {
        var fixture = new KeycloakFixture();

        Assert.Throws<InvalidOperationException>(() => fixture.BaseAddress);
    }
}
