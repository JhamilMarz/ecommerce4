using Npgsql;

[assembly: AssemblyFixture(typeof(Platform.Testing.PostgresFixture))]

namespace Platform.Testing.Tests;

public sealed class PostgresFixtureTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Should_RunQueries_When_DatabaseIsCreated()
    {
        var database = await postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken);

        Assert.Equal(42, await ScalarAsync(database, "SELECT 40 + 2"));
        Assert.Equal(0L, await ScalarAsync(database, "SELECT count(*) FROM pg_tables WHERE schemaname = 'public'"));
    }

    [Fact]
    public async Task Should_IsolateData_When_TwoDatabasesAreCreated()
    {
        var databases = await Task.WhenAll(
            postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken),
            postgres.CreateDatabaseAsync(TestContext.Current.CancellationToken));

        await ScalarAsync(databases[0], "CREATE TABLE only_here (id int)");

        Assert.NotEqual(databases[0], databases[1]);
        Assert.Equal(true, await ScalarAsync(databases[0], "SELECT to_regclass('only_here') IS NOT NULL"));
        Assert.Equal(false, await ScalarAsync(databases[1], "SELECT to_regclass('only_here') IS NOT NULL"));
    }

    [Fact]
    public async Task Should_RemoveContainer_When_Disposed()
    {
        var own = new PostgresFixture();
        await own.InitializeAsync();
        var database = await own.CreateDatabaseAsync(TestContext.Current.CancellationToken);
        await ScalarAsync(database, "SELECT 1");

        await own.DisposeAsync();
        NpgsqlConnection.ClearAllPools();

        await Assert.ThrowsAnyAsync<NpgsqlException>(() => ScalarAsync(database, "SELECT 1"));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => own.CreateDatabaseAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Should_FailSayingDockerIsRequired_When_DockerIsUnreachable()
    {
        // Nothing listens on port 1, which is what a stopped Docker daemon looks like.
        await using var unreachable = new PostgresFixture("tcp://127.0.0.1:1");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await unreachable.InitializeAsync());

        Assert.Contains("Docker is required", exception.Message, StringComparison.Ordinal);
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }
}
