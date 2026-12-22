using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Platform.Persistence;

/// <summary>
/// Design-time factory for <c>dotnet ef</c>: the module project is its own startup project, with the same Npgsql
/// options (history table in <paramref name="schema"/>) as <see cref="PersistenceExtensions.AddModuleDbContext{TContext}"/>
/// and no connection string. <typeparamref name="TContext"/> needs a public constructor taking its options.
/// </summary>
public abstract class ModuleDbContextFactory<TContext>(string schema) : IDesignTimeDbContextFactory<TContext>
    where TContext : DbContext
{
    public TContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TContext>();
        ModuleSchemaTarget.Configure(options, connectionString: null, schema);
        return (TContext)Activator.CreateInstance(typeof(TContext), options.Options)!;
    }
}
