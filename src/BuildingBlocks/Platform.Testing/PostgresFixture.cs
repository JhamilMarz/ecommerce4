using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Platform.Testing;

/// <summary>
/// One PostgreSQL container per test assembly. Register it with
/// <c>[assembly: AssemblyFixture(typeof(PostgresFixture))]</c>, inject it in the test class constructor
/// and ask for a database with <see cref="CreateDatabaseAsync"/>.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    /// <summary>Must match the postgres service of deploy/docker-compose.yml.</summary>
    public const string Image = "postgres:18-alpine";

    private readonly string? _dockerEndpoint;
    private PostgreSqlContainer? _container;

    /// <summary>Uses the Docker daemon of the current environment.</summary>
    public PostgresFixture()
    {
    }

    internal PostgresFixture(string dockerEndpoint) => _dockerEndpoint = dockerEndpoint;

    /// <summary>Starts the container. xUnit calls it before the first test.</summary>
    public async ValueTask InitializeAsync()
    {
        try
        {
            var builder = new PostgreSqlBuilder(Image);
            if (_dockerEndpoint is not null)
            {
                builder = builder.WithDockerEndpoint(_dockerEndpoint);
            }

            _container = builder.Build();
            await _container.StartAsync();
        }
        catch (Exception exception)
        {
            // Failing, not skipping: a green run must mean that the database tests ran.
            throw new InvalidOperationException(
                $"Docker is required to run these tests. Could not start the {Image} container: {exception.Message}",
                exception);
        }
    }

    /// <summary>Creates an empty database with a unique name and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync(CancellationToken cancellationToken = default)
    {
        var server = _container?.GetConnectionString()
            ?? throw new InvalidOperationException("The PostgreSQL container is not started.");
        var database = $"test_{Guid.NewGuid():N}";

        await using var connection = new NpgsqlConnection(server);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        // Identifiers cannot be parameters; the name is generated here.
        command.CommandText = $"CREATE DATABASE {database}";
        await command.ExecuteNonQueryAsync(cancellationToken);

        return new NpgsqlConnectionStringBuilder(server) { Database = database }.ConnectionString;
    }

    /// <summary>Removes the container. xUnit calls it after the last test.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            _container = null;
        }
    }
}
