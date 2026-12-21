using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Platform.Auth;

/// <summary>
/// Configures the bearer scheme from <see cref="PlatformAuthOptions"/>: keys and issuer from the authority metadata
/// (cached by the handler, no call per request), audience, 30 s clock skew and claims under their JWT names.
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

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = RequireGuidSubject,
            OnChallenge = AuthProblems.WriteChallengeAsync,
        };
    }

    // A token whose sub is not a Guid is not ours: fail it so the challenge answers 401 GENERAL.UNAUTHORIZED.
    private static Task RequireGuidSubject(TokenValidatedContext context)
    {
        if (!Guid.TryParse(context.Principal?.FindFirst("sub")?.Value, out _))
        {
            context.Fail("Invalid subject");
        }

        return Task.CompletedTask;
    }

    public void Configure(JwtBearerOptions options) => Configure(Options.DefaultName, options);
}
