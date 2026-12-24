using Platform.SharedKernel.Results;

namespace Platform.Modules.Tenants.Domain;

/// <summary>Expected failures of the module. Codes are a contract with clients: never rename or reuse one.</summary>
internal static class TenantsErrors
{
    public static readonly Error Busy = Error.Conflict("TENANT.BUSY", "Tenant is being changed, try again");

    public static readonly Error KeyTaken = Error.Conflict("TENANT.KEY_TAKEN", "Tenant key already in use");

    public static readonly Error NotFound = Error.NotFound("TENANT.NOT_FOUND", "Tenant not found");
}
