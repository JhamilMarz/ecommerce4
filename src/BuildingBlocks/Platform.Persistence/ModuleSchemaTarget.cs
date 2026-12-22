using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;

namespace Platform.Persistence;

/// <summary>A module DbContext, its schema, and whether its connection string is set.</summary>
internal sealed partial record ModuleSchemaTarget(Type ContextType, string Schema, bool IsConfigured)
{
    /// <summary>snake_case, at most 63 bytes (the PostgreSQL identifier limit): never needs quoting rules.</summary>
    public static bool IsValidSchema(string schema) => SchemaPattern().IsMatch(schema);

    /// <summary>Npgsql options shared by the runtime registration and the design-time factory.</summary>
    public static void Configure(DbContextOptionsBuilder options, string? connectionString, string schema)
    {
        // Its message names the server and the database. Callers report the failure: the migrator with a warning,
        // requests through the exception handler and the error log.
        options.ConfigureWarnings(warnings => warnings.Log((RelationalEventId.ConnectionError, LogLevel.Debug)));
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Design time and hosts without a database: the model and migrations work, opening a connection fails.
            options.UseNpgsql(npgsql => npgsql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, schema));
            return;
        }

        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, schema));
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex SchemaPattern();
}
