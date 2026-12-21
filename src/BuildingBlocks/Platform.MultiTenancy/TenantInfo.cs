using System.Text.RegularExpressions;

namespace Platform.MultiTenancy;

/// <summary>
/// A tenant whose business data lives in the schema <c>t_&lt;key&gt;</c> (ADR-0003). Always valid: the constructor
/// checks the id and the key, so the schema name is safe to use as an SQL identifier.
/// </summary>
public sealed partial record TenantInfo
{
    /// <summary>Prefix of every tenant schema.</summary>
    public const string SchemaPrefix = "t_";

    /// <summary>Creates a tenant; a bad id or key is a bug and throws.</summary>
    /// <param name="id">Tenant id (Keycloak organization id); not empty.</param>
    /// <param name="key">Immutable tenant key, pattern <c>[a-z0-9_]{3,30}</c>.</param>
    /// <exception cref="ArgumentException">Empty id or key outside the pattern.</exception>
    public TenantInfo(Guid id, string key)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("The tenant id must not be empty.", nameof(id));
        }

        if (!IsValidKey(key))
        {
            throw new ArgumentException("The tenant key must match [a-z0-9_]{3,30}.", nameof(key));
        }

        Id = id;
        Key = key;
        Schema = SchemaPrefix + key;
    }

    /// <summary>Tenant id.</summary>
    public Guid Id { get; }

    /// <summary>Tenant key, pattern <c>[a-z0-9_]{3,30}</c>.</summary>
    public string Key { get; }

    /// <summary>Schema of the business data of the tenant: <c>t_&lt;key&gt;</c>.</summary>
    public string Schema { get; }

    /// <summary>True when <paramref name="key"/> matches <c>[a-z0-9_]{3,30}</c>.</summary>
    public static bool IsValidKey(string? key) => key is not null && KeyPattern().IsMatch(key);

    [GeneratedRegex(@"^[a-z0-9_]{3,30}\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
