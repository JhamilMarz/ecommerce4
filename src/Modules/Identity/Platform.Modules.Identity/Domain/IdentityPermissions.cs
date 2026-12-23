namespace Platform.Modules.Identity.Domain;

/// <summary>Tenant permissions of the module. Names are a contract with roles: never rename or reuse one.</summary>
internal static class IdentityPermissions
{
    public const string UsersInvite = "identity.users.invite";
    public const string UsersRead = "identity.users.read";
    public const string UsersUpdate = "identity.users.update";
}
