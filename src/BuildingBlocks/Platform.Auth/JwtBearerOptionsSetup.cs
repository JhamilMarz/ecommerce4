using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Platform.Auth;

/// <summary>
/// Configures the bearer scheme from <see cref="PlatformAuthOptions"/>: keys and issuer from the authority metadata
/// (cached by the handler, no call per request), audience, RS256 only, access tokens only, 30 s clock skew and claims
/// under their JWT names.
/// </summary>
internal sealed class JwtBearerOptionsSetup(IOptions<PlatformAuthOptions> auth, IHostEnvironment environment)
    : IConfigureNamedOptions<JwtBearerOptions>
{
    /// <summary>The access token lives 5 minutes (ADR-0002), so a small skew is enough.</summary>
    public static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        var settings = auth.Value;
        options.Authority = settings.Authority;
        options.Audience = settings.Audience;
        options.RequireHttpsMetadata = !environment.IsDevelopment();

        // Claims keep their JWT names (sub, organization, roles) instead of the legacy XML claim types.
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "sub";
        options.TokenValidationParameters.ClockSkew = ClockSkew;
        // The realm signs with RS256: anything else (none, HMAC with the public key, other RSA sizes) is refused.
        options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = RequireAccessTokenOfAUser,
            OnChallenge = AuthProblems.WriteChallengeAsync,
        };
    }

    // Keycloak names the kind of token in the "typ" claim: "Bearer" for access tokens, "ID" or "Refresh" otherwise.
    // A token that is not an access token, or whose sub is not a Guid (not ours), fails: the challenge answers 401
    // GENERAL.UNAUTHORIZED.
    private static Task RequireAccessTokenOfAUser(TokenValidatedContext context)
    {
        if (context.Principal?.FindFirst("typ")?.Value != "Bearer")
        {
            context.Fail(SecurityLog.NotAccessToken);
        }
        else if (!Guid.TryParse(context.Principal.FindFirst("sub")?.Value, out _))
        {
            context.Fail(SecurityLog.InvalidSubject);
        }

        return Task.CompletedTask;
    }

    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);
}
