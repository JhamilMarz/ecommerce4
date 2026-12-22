namespace Platform.Modules.Tenants.Domain;

/// <summary>Lifecycle state of a tenant.</summary>
internal enum TenantStatus
{
    Active,
    Suspended,
}

/// <summary>The states as stored and as the API reads and writes them.</summary>
internal static class TenantStatusNames
{
    public const string Active = "active";
    public const string Suspended = "suspended";
}
