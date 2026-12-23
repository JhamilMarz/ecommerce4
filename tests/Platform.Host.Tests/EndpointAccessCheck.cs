using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Platform.Auth;

namespace Platform.Host.Tests;

/// <summary>Finds the routes that do not declare who may call them (ADR-0014).</summary>
internal static class EndpointAccessCheck
{
    /// <summary>
    /// Returns <c>METHOD route</c> for each endpoint without a permission or platform admin declaration.
    /// An anonymous endpoint is one of them even with a declaration, because anonymous access skips it.
    /// </summary>
    public static IReadOnlyList<string> UndeclaredRoutes(IEnumerable<Endpoint> endpoints) =>
    [
        .. endpoints
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || endpoint.Metadata.GetMetadata<AccessDeclarationMetadata>() is null)
            .SelectMany(Describe)
            .Order(StringComparer.Ordinal),
    ];

    private static IEnumerable<string> Describe(Endpoint endpoint)
    {
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText ?? endpoint.DisplayName;
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;

        return methods is { Count: > 0 }
            ? methods.Select(method => $"{method} {route}")
            : [$"ANY {route}"];
    }
}
