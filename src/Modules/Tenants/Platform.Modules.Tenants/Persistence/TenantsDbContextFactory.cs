using Platform.Persistence;

namespace Platform.Modules.Tenants.Persistence;

/// <summary>Used by <c>dotnet ef</c> only.</summary>
internal sealed class TenantsDbContextFactory() : ModuleDbContextFactory<TenantsDbContext>(TenantsDbContext.Schema);
