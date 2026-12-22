using Microsoft.EntityFrameworkCore;
using Platform.Modules.Tenants.Domain;

namespace Platform.Modules.Tenants.Persistence;

internal sealed class TenantsDbContext(DbContextOptions<TenantsDbContext> options) : DbContext(options)
{
    public const string Schema = "tenants";

    public DbSet<Tenant> Tenants => Set<Tenant>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new TenantConfiguration());
    }
}
