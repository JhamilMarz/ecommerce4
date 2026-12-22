namespace Platform.Modules.Tenants.Domain;

/// <summary>Tenant permissions of the module. Names are a contract with roles: never rename or reuse one.</summary>
internal static class TenantsPermissions
{
    public const string SettingsRead = "tenants.settings.read";

    public const string SettingsUpdate = "tenants.settings.update";
}
