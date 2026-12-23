using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;

namespace Platform.Auth;

/// <summary>Per-endpoint access declarations for tenant permissions and platform administration.</summary>
public static class RequirePermissionExtensions
{
    /// <summary>
    /// Requires the caller to hold <paramref name="permission"/> in their tenant. Several calls require all of them.
    /// Users without tenant, including platform admins, are denied (403).
    /// </summary>
    /// <exception cref="ArgumentException">The name does not match <c>&lt;module&gt;.&lt;resource&gt;.&lt;action&gt;</c>; thrown when the endpoint is mapped.</exception>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionName.ThrowIfInvalid(permission, nameof(permission));

        return builder
            .RequireAuthorization(policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(permission)))
            .WithMetadata(AccessDeclarationMetadata.Instance);
    }

    /// <summary>Requires the caller to be a platform admin (realm role <c>platform-admin</c>); others get 403.</summary>
    public static TBuilder RequirePlatformAdmin<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder
            .RequireAuthorization(policy => policy
                .RequireAuthenticatedUser()
                .AddRequirements(PlatformAdminRequirement.Instance))
            .WithMetadata(AccessDeclarationMetadata.Instance);
    }
}

internal sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

internal sealed class PlatformAdminRequirement : IAuthorizationRequirement
{
    public static PlatformAdminRequirement Instance { get; } = new();
}

internal sealed class PermissionHandler(ICurrentUser user, IPermissionChecker checker)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        // Tenant data and platform administration are separate: a platform admin never passes here.
        if (user.IsPlatformAdmin)
        {
            return;
        }

        var cancellationToken = (context.Resource as Microsoft.AspNetCore.Http.HttpContext)?.RequestAborted
            ?? CancellationToken.None;
        if (await checker.HasPermissionAsync(requirement.Permission, cancellationToken).ConfigureAwait(false))
        {
            context.Succeed(requirement);
        }
    }
}

internal sealed class PlatformAdminHandler(ICurrentUser user) : AuthorizationHandler<PlatformAdminRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PlatformAdminRequirement requirement)
    {
        if (user.IsPlatformAdmin)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
