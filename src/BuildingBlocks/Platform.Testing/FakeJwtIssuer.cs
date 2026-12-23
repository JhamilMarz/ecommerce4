using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Testing;

/// <summary>
/// Signs RS256 tokens with an RSA key created in memory, so tests need no Keycloak and no network.
/// Configure the host with <see cref="FakeJwtIssuerExtensions.TrustFakeJwtIssuer"/>.
/// </summary>
public sealed class FakeJwtIssuer : IDisposable
{
    /// <summary>Fixed public issuer value of every token.</summary>
    public const string Issuer = "https://fake-issuer.test/realms/platform";

    /// <summary>Fixed public audience value of every token.</summary>
    public const string Audience = "platform-api";

    private const string KeyId = "fake-issuer-key";
    private static readonly TimeSpan _lifetime = TimeSpan.FromHours(1);

    private readonly TimeProvider _timeProvider;
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly JsonWebTokenHandler _handler = new();

    /// <summary>Creates an issuer with its own key. The time provider decides when tokens start and expire.</summary>
    public FakeJwtIssuer(TimeProvider? timeProvider = null) => _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>Public key only: what a host needs to validate the tokens.</summary>
    public SecurityKey ValidationKey
    {
        get
        {
            var parameters = _rsa.ExportParameters(includePrivateParameters: false);
            return new RsaSecurityKey(parameters) { KeyId = KeyId };
        }
    }

    /// <summary>Token of a tenant user: <c>organization</c> object, <c>roles</c> array, optional locale and zone.</summary>
    public string CreateTenantUserToken(
        Guid userId,
        string tenantKey,
        Guid tenantId,
        IEnumerable<Guid>? roleIds = null,
        string? locale = null,
        string? zone = null,
        IReadOnlyDictionary<string, object>? extraClaims = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantKey);

        var claims = BaseClaims(userId, locale, zone);
        claims["organization"] = new Dictionary<string, object>
        {
            [tenantKey] = new Dictionary<string, object> { ["id"] = tenantId.ToString() },
        };
        claims["roles"] = (roleIds ?? []).Select(id => id.ToString()).ToArray();

        return CreateToken(Merge(claims, extraClaims));
    }

    /// <summary>Token of the platform admin: <c>realm_access.roles</c> has <c>platform-admin</c>, no <c>organization</c>.</summary>
    public string CreatePlatformAdminToken(
        Guid userId,
        string? locale = null,
        string? zone = null,
        IReadOnlyDictionary<string, object>? extraClaims = null)
    {
        var claims = BaseClaims(userId, locale, zone);
        claims["realm_access"] = new Dictionary<string, object> { ["roles"] = new[] { "platform-admin" } };

        return CreateToken(Merge(claims, extraClaims));
    }

    /// <summary>
    /// Valid token with these claims. Use it for any shape the helpers do not cover. Like every token of this issuer it
    /// is an access token (<c>typ</c> = <c>Bearer</c>), unless <paramref name="claims"/> sets <c>typ</c>.
    /// </summary>
    public string CreateToken(IReadOnlyDictionary<string, object> claims) => Sign(claims, Issuer, Audience, _rsa, expired: false);

    /// <summary>Token whose lifetime ended one hour ago.</summary>
    public string CreateExpiredToken(IReadOnlyDictionary<string, object>? claims = null) =>
        Sign(claims ?? DefaultClaims(), Issuer, Audience, _rsa, expired: true);

    /// <summary>Token signed by a different key than <see cref="ValidationKey"/>, with the same key id.</summary>
    public string CreateTokenSignedByOtherKey(IReadOnlyDictionary<string, object>? claims = null)
    {
        using var other = RSA.Create(2048);
        return Sign(claims ?? DefaultClaims(), Issuer, Audience, other, expired: false);
    }

    /// <summary>Token with an issuer the host does not trust.</summary>
    public string CreateTokenWithWrongIssuer(IReadOnlyDictionary<string, object>? claims = null) =>
        Sign(claims ?? DefaultClaims(), "https://other-issuer.test/realms/other", Audience, _rsa, expired: false);

    /// <summary>Token with an audience the host does not accept.</summary>
    public string CreateTokenWithWrongAudience(IReadOnlyDictionary<string, object>? claims = null) =>
        Sign(claims ?? DefaultClaims(), Issuer, "other-api", _rsa, expired: false);

    /// <inheritdoc />
    public void Dispose() => _rsa.Dispose();

    private static Dictionary<string, object> BaseClaims(Guid userId, string? locale, string? zone)
    {
        var claims = new Dictionary<string, object> { ["sub"] = userId.ToString() };
        if (locale is not null)
        {
            claims["locale"] = locale;
        }

        if (zone is not null)
        {
            claims["zoneinfo"] = zone;
        }

        return claims;
    }

    private static Dictionary<string, object> DefaultClaims() => new() { ["sub"] = Guid.NewGuid().ToString() };

    private static Dictionary<string, object> Merge(
        Dictionary<string, object> claims,
        IReadOnlyDictionary<string, object>? extraClaims)
    {
        if (extraClaims is not null)
        {
            foreach (var (name, value) in extraClaims)
            {
                claims[name] = value;
            }
        }

        return claims;
    }

    private static Dictionary<string, object> AsAccessToken(IReadOnlyDictionary<string, object> claims)
    {
        var all = new Dictionary<string, object>(claims);
        all.TryAdd("typ", "Bearer");
        return all;
    }

    private string Sign(
        IReadOnlyDictionary<string, object> claims,
        string issuer,
        string audience,
        RSA key,
        bool expired)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var (notBefore, expires) = expired
            ? (now - (2 * _lifetime), now - _lifetime)
            : (now, now + _lifetime);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = notBefore,
            Expires = expires,
            IssuedAt = notBefore,
            Claims = AsAccessToken(claims),
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(key) { KeyId = KeyId },
                SecurityAlgorithms.RsaSha256),
        };

        return _handler.CreateToken(descriptor);
    }
}

/// <summary>Host configuration for <see cref="FakeJwtIssuer"/>.</summary>
public static class FakeJwtIssuerExtensions
{
    /// <summary>
    /// Makes every <see cref="JwtBearerOptions"/> of the host trust <paramref name="issuer"/>. Changes only the key,
    /// issuer, audience and metadata (nothing is downloaded): every other validation setting stays as the host set it.
    /// </summary>
    public static IServiceCollection TrustFakeJwtIssuer(this IServiceCollection services, FakeJwtIssuer issuer)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(issuer);

        var key = issuer.ValidationKey;
        return services.ConfigureAll<JwtBearerOptions>(options =>
        {
            options.Authority = null;
            options.MetadataAddress = string.Empty;
            options.RequireHttpsMetadata = false;
            // A static configuration replaces the metadata document: nothing is downloaded.
            options.Configuration = new OpenIdConnectConfiguration { Issuer = FakeJwtIssuer.Issuer };
            options.TokenValidationParameters.IssuerSigningKey = key;
            options.TokenValidationParameters.ValidIssuer = FakeJwtIssuer.Issuer;
            options.TokenValidationParameters.ValidAudience = FakeJwtIssuer.Audience;
        });
    }
}
