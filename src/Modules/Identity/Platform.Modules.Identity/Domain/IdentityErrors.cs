using Platform.SharedKernel.Results;

namespace Platform.Modules.Identity.Domain;

/// <summary>Expected failures of the module. Codes are a contract with clients: never rename or reuse one.</summary>
internal static class IdentityErrors
{
    public static readonly Error EmailTaken = Error.Conflict("IDENTITY.EMAIL_TAKEN", "Email already in use");

    public static readonly Error UserNotFound = Error.NotFound("IDENTITY.USER_NOT_FOUND", "User not found");

    public static readonly Error TenantNotFound = Error.NotFound("IDENTITY.TENANT_NOT_FOUND", "Tenant not found");

    public static readonly Error TenantSuspended =
        Error.BusinessRule("IDENTITY.TENANT_SUSPENDED", "The tenant is suspended");

    public static readonly Error CannotDisableSelf =
        Error.BusinessRule("IDENTITY.CANNOT_DISABLE_SELF", "You cannot disable yourself");

    public static readonly Error CannotEnableSelf =
        Error.BusinessRule("IDENTITY.CANNOT_ENABLE_SELF", "You cannot enable yourself");

    public static readonly Error InvitationAccepted =
        Error.BusinessRule("IDENTITY.INVITATION_ACCEPTED", "The user already accepted the invitation");

    public static readonly Error UserDisabled =
        Error.BusinessRule("IDENTITY.USER_DISABLED", "The user is disabled");
}
