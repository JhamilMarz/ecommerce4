using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Platform.Auth;

/// <summary>Scoped view of the claims of the request. Claims are read once, on first use.</summary>
internal sealed partial class CurrentUser(IHttpContextAccessor accessor, ILogger<CurrentUser> logger) : ICurrentUser
{
    private const string PlatformAdminRole = "platform-admin";

    private Snapshot? _snapshot;

    public bool IsAuthenticated => Current.IsAuthenticated;

    public Guid UserId => Current.UserId;

    public CurrentTenant? Tenant => Current.Tenant;

    public IReadOnlyList<Guid> RoleIds => Current.RoleIds;

    public string? Locale => Current.Locale;

    public string? TimeZone => Current.TimeZone;

    public bool IsPlatformAdmin => Current.IsPlatformAdmin;

    private Snapshot Current => _snapshot ??= Read();

    [GeneratedRegex(@"^[a-z0-9_]{3,30}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TenantKeyPattern();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Token of user {UserId} has no usable tenant")]
    private static partial void LogNoTenant(ILogger logger, Guid userId);

    private static bool TryParseTenant(IEnumerable<Claim> claims, out CurrentTenant? tenant)
    {
        tenant = null;
        var organizations = new List<(string Key, JsonElement Value)>();
        foreach (var claim in claims)
        {
            try
            {
                using var document = JsonDocument.Parse(claim.Value);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                foreach (var property in document.RootElement.EnumerateObject())
                {
                    organizations.Add((property.Name, property.Value.Clone()));
                }
            }
            catch (JsonException)
            {
                return false;
            }
        }

        if (organizations.Count != 1)
        {
            return false;
        }

        var (key, value) = organizations[0];
        if (!TenantKeyPattern().IsMatch(key)
            || value.ValueKind != JsonValueKind.Object
            || !value.TryGetProperty("id", out var idElement)
            || idElement.ValueKind != JsonValueKind.String
            || !Guid.TryParse(idElement.GetString(), out var id)
            || id == Guid.Empty)
        {
            return false;
        }

        tenant = new CurrentTenant(key, id);
        return true;
    }

    private static List<Guid> ReadRoleIds(IEnumerable<Claim> claims)
    {
        var ids = new List<Guid>();
        foreach (var claim in claims)
        {
            foreach (var value in Values(claim.Value))
            {
                if (Guid.TryParse(value, out var id) && !ids.Contains(id))
                {
                    ids.Add(id);
                }
            }
        }

        return ids;
    }

    // A claim is one string, or a JSON array of strings when the handler keeps the array as one value.
    private static List<string> Values(string value)
    {
        var trimmed = value.AsSpan().TrimStart();
        if (trimmed.StartsWith("["))
        {
            try
            {
                using var document = JsonDocument.Parse(value);
                return document.RootElement.ValueKind == JsonValueKind.Array
                    ? [.. document.RootElement.EnumerateArray()
                        .Where(e => e.ValueKind == JsonValueKind.String)
                        .Select(e => e.GetString()!)]
                    : [];
            }
            catch (JsonException)
            {
                return [];
            }
        }

        return [value];
    }

    private static bool HasPlatformAdminRole(IEnumerable<Claim> claims)
    {
        foreach (var claim in claims)
        {
            try
            {
                using var document = JsonDocument.Parse(claim.Value);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("roles", out var roles)
                    && roles.ValueKind == JsonValueKind.Array
                    && roles.EnumerateArray().Any(r =>
                        r.ValueKind == JsonValueKind.String && r.GetString() == PlatformAdminRole))
                {
                    return true;
                }
            }
            catch (JsonException)
            {
                // Malformed claim: not an admin.
            }
        }

        return false;
    }

    private Snapshot Read()
    {
        var principal = accessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true
            || !Guid.TryParse(principal.FindFirstValue("sub"), out var userId))
        {
            return Snapshot.Anonymous;
        }

        var isPlatformAdmin = HasPlatformAdminRole(principal.FindAll("realm_access"));
        var hasTenant = TryParseTenant(principal.FindAll("organization"), out var tenant);
        if (!hasTenant && !isPlatformAdmin)
        {
            LogNoTenant(logger, userId);
        }

        return new Snapshot(
            true,
            userId,
            tenant,
            ReadRoleIds(principal.FindAll("roles")),
            principal.FindFirstValue("locale"),
            principal.FindFirstValue("zoneinfo"),
            isPlatformAdmin);
    }

    private sealed record Snapshot(
        bool IsAuthenticated,
        Guid UserId,
        CurrentTenant? Tenant,
        IReadOnlyList<Guid> RoleIds,
        string? Locale,
        string? TimeZone,
        bool IsPlatformAdmin)
    {
        public static readonly Snapshot Anonymous = new(false, Guid.Empty, null, [], null, null, false);
    }
}
